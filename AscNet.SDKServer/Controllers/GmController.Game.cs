using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AscNet.GameServer;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using MongoDB.Driver;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AscNet.SDKServer.Controllers
{
    internal sealed partial class GmController
    {
        private const string GmSettingsId = "game";
        private static readonly object GameOperationLock = new();

        private sealed class GameSettings
        {
            public string GamePath { get; set; } = string.Empty;
            public string PatchDir { get; set; } = string.Empty;
            public string SdkActiveProfile { get; set; } = string.Empty;
        }

        private sealed record PatchTarget(string RelativePath, string SourceName);

        private sealed record GameProcessInfo(int Pid, string Name);

        private sealed record SdkAccountInfo(string Cuid, string Username, string LoginType, string Kind, string Token);

        private sealed class SdkCacheInfo
        {
            public string LastLoginCuid { get; set; } = string.Empty;
            public List<SdkAccountInfo> Accounts { get; set; } = [];
        }

        private static IResult GetGameSettings(HttpContext ctx) =>
            Json(new { ok = true, settings = BuildSettingsData(ctx) });

        private static object BuildSettingsData(HttpContext ctx)
        {
            GameSettings settings = LoadGameSettings();
            string repo = RepoRoot();
            string gamePath = ResolvePath(settings.GamePath, repo);
            string patchDir = ResolvePatchDir(settings, repo);
            bool gamePathExists = gamePath.Length > 0 && Directory.Exists(gamePath);
            bool gamePathValid = gamePathExists && File.Exists(Path.Combine(gamePath, "PGR.exe"));
            bool patchDirExists = Directory.Exists(patchDir);
            bool cnLayout = gamePathValid ? IsCnLayout(gamePath) : true;
            List<PatchTarget> targets = gamePathValid ? ExpectedPatchTargets(gamePath) : ExpectedPatchTargets(null, cnLayout);
            List<string> missingSource = targets
                .Where(target => !File.Exists(Path.Combine(patchDir, target.SourceName)))
                .Select(target => target.SourceName)
                .ToList();

            JObject? state = TryReadState(gamePathValid ? gamePath : string.Empty);
            (string patchState, List<object> files) = BuildPatchStatus(gamePath, patchDir, targets, state);
            List<GameProcessInfo> processes = ListGameProcesses();
            string origin = ResolveServerOrigin(ctx);

            return new
            {
                gamePath = settings.GamePath,
                patchDir = settings.PatchDir,
                resolvedPatchDir = patchDir,
                gamePathExists,
                gamePathValid,
                patchDirExists,
                sourceReady = missingSource.Count == 0,
                missingSourceFiles = missingSource,
                cnLayout,
                state = patchState,
                files,
                gameRunning = processes.Count > 0,
                gameProcesses = processes.Select(process => new { pid = process.Pid, name = process.Name }).ToList(),
                serverPid = Environment.ProcessId,
                serverListening = Server.Instance.IsListening,
                origin,
                gmUrl = origin + "/gm",
                sdk = BuildSdkStatus(gamePath, settings),
            };
        }

        private static GameSettings LoadGameSettings()
        {
            BsonDocument? doc = AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_settings")
                .Find(Builders<BsonDocument>.Filter.Eq("_id", GmSettingsId)).FirstOrDefault();
            if (doc is null)
                return new GameSettings();
            return new GameSettings
            {
                GamePath = doc.GetValue("gamePath", string.Empty).AsString,
                PatchDir = doc.GetValue("patchDir", string.Empty).AsString,
                SdkActiveProfile = doc.GetValue("sdkActiveProfile", string.Empty).AsString,
            };
        }

        private static void SaveGameSettings(GameSettings settings)
        {
            AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_settings").ReplaceOne(
                Builders<BsonDocument>.Filter.Eq("_id", GmSettingsId),
                new BsonDocument
                {
                    ["_id"] = GmSettingsId,
                    ["gamePath"] = settings.GamePath,
                    ["patchDir"] = settings.PatchDir,
                    ["sdkActiveProfile"] = settings.SdkActiveProfile,
                    ["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                },
                new ReplaceOptions { IsUpsert = true });
        }

        private static async Task<IResult> SaveGameSettingsRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            GameSettings current = LoadGameSettings();
            GameSettings next = new() { SdkActiveProfile = current.SdkActiveProfile };
            next.GamePath = (body.ContainsKey("gamePath") ? body.Value<string>("gamePath") ?? string.Empty : current.GamePath).Trim();
            next.PatchDir = (body.ContainsKey("patchDir") ? body.Value<string>("patchDir") ?? string.Empty : current.PatchDir).Trim();
            SaveGameSettings(next);
            Audit(ctx, "settings", 0, $"gamePath={next.GamePath}; patchDir={next.PatchDir}");
            return Json(new { ok = true, message = "路径设置已保存。", settings = BuildSettingsData(ctx) });
        }

        private static async Task<IResult> LaunchGameRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            GameSettings settings = LoadGameSettings();
            if (body.ContainsKey("gamePath") || body.ContainsKey("patchDir"))
            {
                settings.GamePath = (body.ContainsKey("gamePath") ? body.Value<string>("gamePath") ?? string.Empty : settings.GamePath).Trim();
                settings.PatchDir = (body.ContainsKey("patchDir") ? body.Value<string>("patchDir") ?? string.Empty : settings.PatchDir).Trim();
                SaveGameSettings(settings);
            }

            string repo = RepoRoot();
            string gamePath = ResolvePath(settings.GamePath, repo);
            string patchDir = ResolvePatchDir(settings, repo);
            ValidateGameDir(gamePath);
            if (!Server.Instance.IsListening)
                throw new InvalidOperationException("游戏服务端 TCP 尚未监听，无法启动游戏。");

            string origin = ResolveServerOrigin(ctx);
            int pid;
            int stopped;
            List<string> applied;
            object sdkSwitch;
            lock (GameOperationLock)
            {
                stopped = KillGameProcesses();
                applied = ApplyPatchLocked(gamePath, patchDir);
                sdkSwitch = SwitchSdkProfile(gamePath, "offline");
                ProcessStartInfo startInfo = new()
                {
                    FileName = Path.Combine(gamePath, "PGR.exe"),
                    WorkingDirectory = gamePath,
                    UseShellExecute = false,
                };
                startInfo.Environment["ASCNET_PATCH_ORIGIN"] = origin;
                Process? process = Process.Start(startInfo);
                if (process is null)
                    throw new InvalidOperationException("无法启动 PGR.exe。");
                pid = process.Id;
                process.Dispose();
            }

            Audit(ctx, "game-launch", 0, $"gamePath={gamePath}; pid={pid}; origin={origin}; stopped={stopped}; applied={applied.Count}");
            string stoppedText = stopped > 0 ? $"（已先停止 {stopped} 个旧游戏进程）" : string.Empty;
            return Json(new
            {
                ok = true,
                message = $"补丁已注入，游戏启动中…{stoppedText}",
                pid,
                gamePath,
                origin,
                stopped,
                appliedFiles = applied.Count,
                sdkSwitch,
                settings = BuildSettingsData(ctx),
            });
        }

        private static async Task<IResult> LaunchOfficialGameRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            GameSettings settings = LoadGameSettings();
            if (body.ContainsKey("gamePath") || body.ContainsKey("patchDir"))
            {
                settings.GamePath = (body.ContainsKey("gamePath") ? body.Value<string>("gamePath") ?? string.Empty : settings.GamePath).Trim();
                settings.PatchDir = (body.ContainsKey("patchDir") ? body.Value<string>("patchDir") ?? string.Empty : settings.PatchDir).Trim();
                SaveGameSettings(settings);
            }

            string repo = RepoRoot();
            string gamePath = ResolvePath(settings.GamePath, repo);
            ValidateGameDir(gamePath);
            int pid;
            int stopped;
            bool patchRestored;
            object sdkSwitch;
            lock (GameOperationLock)
            {
                stopped = KillGameProcesses();
                string statePath = Path.Combine(gamePath, ".ascnet-launcher", "state.json");
                patchRestored = File.Exists(statePath);
                if (patchRestored)
                    RestorePatchLocked(gamePath);
                sdkSwitch = SwitchSdkProfile(gamePath, "official");
                ProcessStartInfo startInfo = new()
                {
                    FileName = Path.Combine(gamePath, "PGR.exe"),
                    WorkingDirectory = gamePath,
                    UseShellExecute = false,
                };
                startInfo.Environment.Remove("ASCNET_PATCH_ORIGIN");
                Process? process = Process.Start(startInfo);
                if (process is null)
                    throw new InvalidOperationException("无法启动 PGR.exe。");
                pid = process.Id;
                process.Dispose();
            }

            Audit(ctx, "game-launch-official", 0, $"gamePath={gamePath}; pid={pid}; patchRestored={patchRestored}; stopped={stopped}");
            string patchText = patchRestored ? "客户端补丁已还原" : "客户端已是原版";
            string stoppedText = stopped > 0 ? $"，已停止 {stopped} 个旧游戏进程" : string.Empty;
            return Json(new
            {
                ok = true,
                message = $"{patchText}，SDK 已切换到官方缓存，游戏启动中…{stoppedText}",
                pid,
                gamePath,
                patchRestored,
                stopped,
                sdkSwitch,
                settings = BuildSettingsData(ctx),
            });
        }

        private static async Task<IResult> StopGameRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            int stopped;
            lock (GameOperationLock)
                stopped = KillGameProcesses();
            Audit(ctx, "game-stop", 0, $"stopped={stopped}");
            return Json(new
            {
                ok = true,
                message = stopped > 0 ? $"已停止游戏进程（{stopped} 个）。" : "当前没有运行中的游戏进程。",
                stopped,
                settings = BuildSettingsData(ctx),
            });
        }

        private static async Task<IResult> ApplyPatchRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            GameSettings settings = LoadGameSettings();
            string repo = RepoRoot();
            string gamePath = ResolvePath(settings.GamePath, repo);
            string patchDir = ResolvePatchDir(settings, repo);
            ValidateGameDir(gamePath);
            List<string> applied;
            lock (GameOperationLock)
            {
                if (ListGameProcesses().Count > 0)
                    throw new InvalidOperationException("游戏正在运行（PGR.exe），请先停止游戏再修改补丁。");
                applied = ApplyPatchLocked(gamePath, patchDir);
            }
            Audit(ctx, "game-patch", 0, $"gamePath={gamePath}; applied={string.Join(',', applied)}");
            return Json(new
            {
                ok = true,
                message = applied.Count > 0 ? $"已注入/更新补丁（{applied.Count} 个文件）。" : "补丁已是最新。",
                appliedFiles = applied,
                settings = BuildSettingsData(ctx),
            });
        }

        private static async Task<IResult> RestorePatchRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            GameSettings settings = LoadGameSettings();
            string repo = RepoRoot();
            string gamePath = ResolvePath(settings.GamePath, repo);
            ValidateGameDir(gamePath);
            List<string>? restored = null;
            lock (GameOperationLock)
            {
                if (ListGameProcesses().Count > 0)
                    throw new InvalidOperationException("游戏正在运行（PGR.exe），请先停止游戏再还原补丁。");
                string statePath = Path.Combine(gamePath, ".ascnet-launcher", "state.json");
                if (File.Exists(statePath))
                    restored = RestorePatchLocked(gamePath);
            }
            if (restored is null)
            {
                Audit(ctx, "game-restore", 0, $"gamePath={gamePath}; noop (no state.json)");
                return Json(new
                {
                    ok = true,
                    message = "客户端当前没有注入补丁，无需还原。",
                    restoredFiles = Array.Empty<string>(),
                    settings = BuildSettingsData(ctx),
                });
            }
            Audit(ctx, "game-restore", 0, $"gamePath={gamePath}; restored={string.Join(',', restored)}");
            return Json(new
            {
                ok = true,
                message = $"已还原补丁（{restored.Count} 个文件）。",
                restoredFiles = restored,
                settings = BuildSettingsData(ctx),
            });
        }

        private static IResult StopServerRequest(HttpContext ctx)
        {
            Audit(ctx, "server-stop", 0, "requested");
            int pid = Environment.ProcessId;
            _ = Task.Run(async () =>
            {
                await Task.Delay(450);
                try { Server.Instance.Stop(); } catch { }
                try { AscNet.SDKServer.SDKServer.Stop(); } catch { }
                await Task.Delay(300);
                Environment.Exit(0);
            });
            return Json(new { ok = true, message = "服务端正在停止…", serverPid = pid });
        }

        // ---- path and process helpers ----

        private static readonly Lazy<string> LazyRepoRoot = new(() =>
        {
            List<string> candidates =
            [
                Directory.GetCurrentDirectory(),
                Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..")),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")),
            ];
            foreach (string candidate in candidates)
            {
                if (File.Exists(Path.Combine(candidate, "AscNet.sln")))
                    return candidate;
            }
            return candidates[0];
        });

        private static string RepoRoot() => LazyRepoRoot.Value;

        private static string ResolvePath(string raw, string repo)
        {
            string trimmed = (raw ?? string.Empty).Trim();
            if (trimmed.Length == 0)
                return string.Empty;
            string expanded = Environment.ExpandEnvironmentVariables(trimmed);
            return Path.IsPathRooted(expanded)
                ? Path.GetFullPath(expanded)
                : Path.GetFullPath(Path.Combine(repo, expanded));
        }

        private static string ResolvePatchDir(GameSettings settings, string repo)
        {
            if (!string.IsNullOrWhiteSpace(settings.PatchDir))
                return ResolvePath(settings.PatchDir, repo);
            string? env = Environment.GetEnvironmentVariable("ASCNET_GM_PATCH_DIR");
            if (!string.IsNullOrWhiteSpace(env))
                return ResolvePath(env, repo);
            return Path.Combine(repo, ".runtime", "patch-build", "patch");
        }

        private static void ValidateGameDir(string gamePath)
        {
            if (gamePath.Length == 0)
                throw new InvalidOperationException("尚未设置游戏安装目录。");
            if (!Directory.Exists(gamePath))
                throw new DirectoryNotFoundException($"游戏目录不存在：{gamePath}");
            if (!File.Exists(Path.Combine(gamePath, "PGR.exe")))
                throw new InvalidOperationException($"游戏目录无效（未找到 PGR.exe）：{gamePath}");
        }

        private static string ResolveServerOrigin(HttpContext? ctx)
        {
            if (ctx is not null && !string.IsNullOrWhiteSpace(ctx.Request.Host.Value))
                return $"{ctx.Request.Scheme}://{ctx.Request.Host.Value}".TrimEnd('/');
            string? env = Environment.GetEnvironmentVariable("ASCNET_PATCH_ORIGIN");
            return !string.IsNullOrWhiteSpace(env) ? env.Trim().TrimEnd('/') : string.Empty;
        }

        private static string ResolveContainedPath(string root, string relative)
        {
            string normalized = relative.Replace('\\', '/');
            string[] parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Any(part => part == "." || part == ".." || part.Contains(':')))
                throw new InvalidOperationException($"不安全的相对路径：{relative}");
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(fullRoot, string.Join(Path.DirectorySeparatorChar, parts)));
            if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"路径越出允许目录：{relative}");
            return full;
        }

        private static bool IsCnLayout(string gamePath)
        {
            string plugins = Path.Combine(gamePath, "PGR_Data", "Plugins");
            if (File.Exists(Path.Combine(plugins, "KRSDKEx.dll")) || File.Exists(Path.Combine(plugins, "libkrsdkcurl.dll")))
                return true;
            if (File.Exists(Path.Combine(plugins, "KRSDK.dll")))
                return false;
            return true;
        }

        private static List<PatchTarget> ExpectedPatchTargets(string? gamePath, bool? cnLayout = null)
        {
            bool cn = cnLayout ?? (gamePath is not null && IsCnLayout(gamePath));
            List<PatchTarget> targets =
            [
                new("version.dll", "version.dll"),
                new("lucia.dll", "lucia.dll"),
                new("libraries.txt", "libraries.txt"),
                new("PGRBase.dll", "PGRBase.dll"),
            ];
            if (!cn)
                targets.Add(new("PGR_Data/Plugins/KRSDK.dll", "KRSDK.dll"));
            return targets;
        }

        private static List<GameProcessInfo> ListGameProcesses()
        {
            List<GameProcessInfo> result = [];
            foreach (Process process in Process.GetProcessesByName("PGR"))
            {
                try
                {
                    result.Add(new GameProcessInfo(process.Id, process.ProcessName + ".exe"));
                }
                finally
                {
                    process.Dispose();
                }
            }
            return result.OrderBy(process => process.Pid).ToList();
        }

        private static int KillGameProcesses()
        {
            int stopped = 0;
            foreach (Process process in Process.GetProcessesByName("PGR"))
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(5000);
                        stopped++;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Process exited between enumeration and kill.
                    if (!process.HasExited)
                        throw new InvalidOperationException($"无法结束游戏进程 {process.Id}：{ex.Message}");
                }
                finally
                {
                    process.Dispose();
                }
            }
            return stopped;
        }

        // ---- patch files and launcher state ----

        private static string HashFile(string path)
        {
            using FileStream stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }

        private static string? HashIfExists(string path) => File.Exists(path) ? HashFile(path) : null;

        private static JObject? TryReadState(string gamePath)
        {
            if (string.IsNullOrEmpty(gamePath))
                return null;
            string statePath = Path.Combine(gamePath, ".ascnet-launcher", "state.json");
            if (!File.Exists(statePath))
                return null;
            try
            {
                return JObject.Parse(File.ReadAllText(statePath));
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static JObject? ReadStateOrThrow(string gamePath)
        {
            string statePath = Path.Combine(gamePath, ".ascnet-launcher", "state.json");
            if (!File.Exists(statePath))
                return null;
            try
            {
                JObject state = JObject.Parse(File.ReadAllText(statePath));
                if (state.Value<int?>("schemaVersion") is int schema && schema != 1)
                    throw new InvalidOperationException($"不支持的补丁状态版本：{schema}");
                return state;
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"补丁状态文件无效：{ex.Message}");
            }
        }

        private static string ReadPatchVersion(string patchDir)
        {
            string[] candidates =
            [
                Path.Combine(patchDir, "supported-client.json"),
                Path.Combine(RepoRoot(), "AscNet.Launcher", "supported-client.json"),
            ];
            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate))
                    continue;
                try
                {
                    JObject json = JObject.Parse(File.ReadAllText(candidate));
                    string? version = json.Value<string>("patchVersion");
                    if (!string.IsNullOrWhiteSpace(version))
                        return version;
                }
                catch (JsonException)
                {
                }
            }
            return string.Empty;
        }

        private static List<string> AllowedPgrBaseOriginals(string patchDir)
        {
            string[] candidates =
            [
                Path.Combine(patchDir, "supported-client.json"),
                Path.Combine(RepoRoot(), "AscNet.Launcher", "supported-client.json"),
            ];
            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate))
                    continue;
                try
                {
                    JObject json = JObject.Parse(File.ReadAllText(candidate));
                    if (json["pgrBase"]?["originals"] is JArray originals)
                        return originals.Values<string>().Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.ToLowerInvariant()).ToList();
                }
                catch (JsonException)
                {
                }
            }
            return [];
        }

        private static (string Hash, string Relative)? FindOriginalPgrBaseBackup(string stateDir, string patchDir)
        {
            string backups = Path.Combine(stateDir, "backups");
            if (!Directory.Exists(backups))
                return null;
            HashSet<string> allowed = new(AllowedPgrBaseOriginals(patchDir), StringComparer.OrdinalIgnoreCase);
            foreach (string candidate in Directory.EnumerateFiles(backups, "PGRBase.dll", SearchOption.AllDirectories))
            {
                string hash = HashFile(candidate);
                if (allowed.Count == 0 || allowed.Contains(hash))
                    return (hash, Path.GetRelativePath(stateDir, candidate).Replace('\\', '/'));
            }
            return null;
        }

        private static (string PatchState, List<object> Files) BuildPatchStatus(string gamePath, string patchDir, List<PatchTarget> targets, JObject? state)
        {
            List<object> rows = [];
            bool gameValid = gamePath.Length > 0 && File.Exists(Path.Combine(gamePath, "PGR.exe"));
            JObject? files = state?["files"] as JObject;
            if (state is not null)
            {
                bool allInstalled = true;
                bool anyMismatch = false;
                bool anyPresent = false;
                foreach (PatchTarget target in targets)
                {
                    string? actual = gameValid ? HashIfExists(ResolveContainedPath(gamePath, target.RelativePath)) : null;
                    JObject? record = files?[target.RelativePath] as JObject;
                    string status;
                    if (record is null)
                    {
                        status = actual is null ? "missing" : "unmanaged";
                        allInstalled = false;
                        anyMismatch |= actual is not null;
                    }
                    else
                    {
                        string? installed = record.Value<string>("installed");
                        string? original = record.Value<string>("original");
                        if (actual is not null && installed is not null && string.Equals(actual, installed, StringComparison.OrdinalIgnoreCase))
                        {
                            status = "installed";
                            anyPresent = true;
                        }
                        else if (actual is null && original is null)
                        {
                            status = "missing";
                            allInstalled = false;
                        }
                        else if (actual is not null && original is not null && string.Equals(actual, original, StringComparison.OrdinalIgnoreCase))
                        {
                            status = "original";
                            allInstalled = false;
                        }
                        else
                        {
                            status = "modified";
                            allInstalled = false;
                            anyMismatch = true;
                        }
                    }
                    rows.Add(new { name = target.RelativePath, exists = actual is not null, status });
                }
                string overall = allInstalled ? "patched" : anyMismatch ? "modified" : anyPresent ? "partial" : "clean";
                return (overall, rows);
            }

            bool allPatched = true;
            bool anyAscnetFile = false;
            foreach (PatchTarget target in targets)
            {
                string? actual = gameValid ? HashIfExists(ResolveContainedPath(gamePath, target.RelativePath)) : null;
                string? sourceHash = HashIfExists(Path.Combine(patchDir, target.SourceName));
                bool matchesSource = actual is not null && sourceHash is not null && string.Equals(actual, sourceHash, StringComparison.OrdinalIgnoreCase);
                if (!matchesSource)
                    allPatched = false;
                if (actual is not null && target.RelativePath != "PGRBase.dll")
                    anyAscnetFile = true;
                rows.Add(new { name = target.RelativePath, exists = actual is not null, status = matchesSource ? "installed" : actual is null ? "missing" : "original" });
            }
            return (allPatched ? "patched" : anyAscnetFile ? "partial" : "clean", rows);
        }

        private static List<string> ApplyPatchLocked(string gamePath, string patchDir)
        {
            ValidateGameDir(gamePath);
            if (!Directory.Exists(patchDir))
                throw new DirectoryNotFoundException($"补丁目录不存在：{patchDir}");
            List<PatchTarget> targets = ExpectedPatchTargets(gamePath);
            List<string> missing = targets
                .Where(target => !File.Exists(Path.Combine(patchDir, target.SourceName)))
                .Select(target => target.SourceName)
                .ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException($"补丁目录缺少文件：{string.Join(", ", missing)}（{patchDir}）");

            string stateDir = Path.Combine(gamePath, ".ascnet-launcher");
            string statePath = Path.Combine(stateDir, "state.json");
            JObject? existingState = ReadStateOrThrow(gamePath);
            string releaseVersion = ReadPatchVersion(patchDir);
            if (releaseVersion.Length == 0)
                releaseVersion = existingState?.Value<string>("releaseVersion") ?? "0.0.0";
            JObject originals = existingState?["originals"] as JObject ?? new JObject();
            foreach (string key in new[] { "PGR.exe", "GameAssembly.dll" })
            {
                if (originals.ContainsKey(key))
                    continue;
                string? hash = HashIfExists(Path.Combine(gamePath, key));
                if (hash is not null)
                    originals[key] = hash;
            }
            JObject newFiles = existingState?["files"] is JObject existingFiles ? (JObject)existingFiles.DeepClone() : new JObject();
            string backupFolder = Path.Combine(stateDir, "backups", Guid.NewGuid().ToString());
            List<string> applied = [];

            Directory.CreateDirectory(stateDir);
            foreach (PatchTarget target in targets)
            {
                string sourcePath = Path.Combine(patchDir, target.SourceName);
                string sourceHash = HashFile(sourcePath);
                string targetPath = ResolveContainedPath(gamePath, target.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                string? currentHash = HashIfExists(targetPath);
                JObject? record = newFiles[target.RelativePath] as JObject;
                string? original;
                string? backup;
                if (record is not null)
                {
                    original = record.Value<string>("original");
                    backup = record.Value<string>("backup");
                    string? installed = record.Value<string>("installed");
                    if (currentHash is not null && currentHash != installed && currentHash != original && currentHash != sourceHash)
                        throw new InvalidOperationException($"补丁文件被修改，拒绝覆盖：{target.RelativePath}");
                    if (backup is not null)
                    {
                        string backupPath = ResolveContainedPath(stateDir, backup);
                        if (!File.Exists(backupPath))
                            throw new InvalidOperationException($"原文件备份缺失：{backup}");
                        if (original is not null && !string.Equals(HashFile(backupPath), original, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException($"原文件备份校验失败：{backup}");
                    }
                }
                else
                {
                    original = null;
                    backup = null;
                    if (currentHash is not null)
                    {
                        if (currentHash == sourceHash)
                        {
                            if (target.RelativePath == "PGRBase.dll" && FindOriginalPgrBaseBackup(stateDir, patchDir) is { } found)
                            {
                                original = found.Hash;
                                backup = found.Relative;
                            }
                        }
                        else
                        {
                            original = currentHash;
                            string backupPath = Path.Combine(backupFolder, target.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                            File.Copy(targetPath, backupPath, overwrite: false);
                            backup = Path.GetRelativePath(stateDir, backupPath).Replace('\\', '/');
                        }
                    }
                }
                newFiles[target.RelativePath] = new JObject
                {
                    ["original"] = original is null ? JValue.CreateNull() : new JValue(original),
                    ["installed"] = sourceHash,
                    ["backup"] = backup is null ? JValue.CreateNull() : new JValue(backup),
                };
                if (currentHash != sourceHash)
                {
                    string temp = targetPath + $".gm-{Guid.NewGuid():N}.tmp";
                    try
                    {
                        File.Copy(sourcePath, temp, overwrite: true);
                        File.Move(temp, targetPath, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(temp))
                            File.Delete(temp);
                    }
                    applied.Add(target.RelativePath);
                }
            }

            JObject newState = new()
            {
                ["schemaVersion"] = 1,
                ["releaseVersion"] = releaseVersion,
                ["originals"] = originals,
                ["files"] = newFiles,
            };
            if (existingState?["stray"] is JToken stray)
                newState["stray"] = stray.DeepClone();
            WriteStateAtomic(statePath, newState);
            return applied;
        }

        private static void WriteStateAtomic(string statePath, JObject state)
        {
            string temp = statePath + $".gm-{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temp, state.ToString(Formatting.Indented) + "\n");
                File.Move(temp, statePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        private static List<string> RestorePatchLocked(string gamePath)
        {
            ValidateGameDir(gamePath);
            string stateDir = Path.Combine(gamePath, ".ascnet-launcher");
            string statePath = Path.Combine(stateDir, "state.json");
            JObject? state = ReadStateOrThrow(gamePath);
            if (state is null)
                throw new InvalidOperationException("没有可还原的补丁状态（.ascnet-launcher\\state.json 不存在）。");
            JObject? files = state["files"] as JObject ?? new JObject();
            List<(string Relative, string? Original, string? Backup, string? Installed)> entries = [];
            foreach (JProperty property in files.Properties())
            {
                string relative = property.Name;
                _ = ResolveContainedPath(gamePath, relative);
                if (property.Value is not JObject record)
                    throw new InvalidOperationException($"补丁状态条目无效：{relative}");
                string? original = record.Value<string>("original");
                string? backup = record.Value<string>("backup");
                string? installed = record.Value<string>("installed");
                if (backup is not null)
                {
                    string backupPath = ResolveContainedPath(stateDir, backup);
                    if (!File.Exists(backupPath))
                        throw new InvalidOperationException($"原文件备份缺失：{backup}");
                    if (original is not null && !string.Equals(HashFile(backupPath), original, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"原文件备份校验失败：{backup}");
                }
                entries.Add((relative, original, backup, installed));
            }
            foreach ((string relative, string? original, string? _, string? installed) in entries)
            {
                string targetPath = ResolveContainedPath(gamePath, relative);
                string? actual = HashIfExists(targetPath);
                if (actual is not null && actual != original && actual != installed)
                    throw new InvalidOperationException($"补丁文件已被修改，拒绝还原：{relative}");
            }

            List<string> restored = [];
            foreach ((string relative, string? _, string? backup, string? _) in entries)
            {
                string targetPath = ResolveContainedPath(gamePath, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                if (backup is not null)
                {
                    string backupPath = ResolveContainedPath(stateDir, backup);
                    string temp = targetPath + $".gm-{Guid.NewGuid():N}.tmp";
                    try
                    {
                        File.Copy(backupPath, temp, overwrite: true);
                        File.Move(temp, targetPath, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(temp))
                            File.Delete(temp);
                    }
                }
                else if (File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                }
                restored.Add(relative);
            }
            File.Delete(statePath);
            string journalPath = Path.Combine(stateDir, "journal.json");
            if (File.Exists(journalPath))
                File.Delete(journalPath);
            return restored;
        }

        // ---- CN SDK account profiles (official / offline) ----

        private static string SdkProfileRoot() => Path.Combine(RepoRoot(), ".runtime", "sdk-profiles");

        private static string ResolveSdkDataDir(string gamePath)
        {
            if (string.IsNullOrWhiteSpace(gamePath))
                return string.Empty;
            string configPath = Path.Combine(gamePath, "PGR_Data", "Plugins", "KRSDKRes", "KRSDKConfig.json");
            if (!File.Exists(configPath))
                return string.Empty;
            try
            {
                JObject config = JObject.Parse(File.ReadAllText(configPath));
                string? project = config.Value<string>("KR_ProjectId");
                string? product = config.Value<string>("KR_ProductId");
                if (string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(product))
                    return string.Empty;
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrWhiteSpace(appData))
                    return string.Empty;
                return Path.Combine(appData, "KR_" + project.Trim(), product.Trim());
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }

        private static string ClassifySdkAccount(string token, string loginType)
        {
            if (token.StartsWith("1.", StringComparison.Ordinal))
                return "official";
            if (token.StartsWith("0.", StringComparison.Ordinal) || (token.Length > 0 && !token.Contains('.')))
                return "offline";
            return loginType == "1" ? "official" : "offline";
        }

        private static SdkCacheInfo? ReadSdkCache(string directory)
        {
            string path = Path.Combine(directory, "KRSDKUserCache.json");
            if (!File.Exists(path))
                return null;
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                byte[] plain = raw.Select(value => (byte)(value ^ 9)).ToArray();
                JObject json = JObject.Parse(Encoding.UTF8.GetString(plain));
                SdkCacheInfo info = new() { LastLoginCuid = json.Value<string>("last_login_cuid") ?? string.Empty };
                if (json["account_list"] is JArray accounts)
                {
                    foreach (JToken token in accounts)
                    {
                        if (token is not JObject account)
                            continue;
                        string cuid = account.Value<string>("cuid") ?? string.Empty;
                        string username = account.Value<string>("username") ?? string.Empty;
                        string loginType = account["loginType"]?.ToString() ?? string.Empty;
                        string accountToken = account.Value<string>("token") ?? string.Empty;
                        info.Accounts.Add(new SdkAccountInfo(cuid, username, loginType, ClassifySdkAccount(accountToken, loginType), accountToken));
                    }
                }
                return info;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static List<object> SdkAccountViews(SdkCacheInfo? cache) =>
            (cache?.Accounts ?? []).Select(account => (object)new
            {
                cuid = account.Cuid,
                username = account.Username,
                loginType = account.LoginType,
                kind = account.Kind,
            }).ToList();

        private static object BuildSdkProfileStatus(string profileRoot, string mode)
        {
            string files = Path.Combine(profileRoot, mode, "files");
            bool exists = File.Exists(Path.Combine(files, "KRSDKUserCache.json"));
            SdkCacheInfo? cache = exists ? ReadSdkCache(files) : null;
            SdkAccountInfo? last = cache?.Accounts.FirstOrDefault(account => account.Cuid == cache.LastLoginCuid);
            long savedAt = 0;
            string metaPath = Path.Combine(profileRoot, mode, "meta.json");
            if (File.Exists(metaPath))
            {
                try
                {
                    savedAt = JObject.Parse(File.ReadAllText(metaPath)).Value<long?>("savedAt") ?? 0;
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                }
            }
            return new
            {
                exists,
                savedAt,
                lastLoginCuid = cache?.LastLoginCuid ?? string.Empty,
                lastLoginName = last?.Username ?? string.Empty,
                lastLoginKind = last?.Kind ?? string.Empty,
                accounts = SdkAccountViews(cache),
            };
        }

        private static object BuildSdkStatus(string gamePath, GameSettings settings)
        {
            string dataDir = ResolveSdkDataDir(gamePath);
            string profileRoot = SdkProfileRoot();
            SdkCacheInfo? current = dataDir.Length > 0 && Directory.Exists(dataDir) ? ReadSdkCache(dataDir) : null;
            SdkAccountInfo? last = current?.Accounts.FirstOrDefault(account => account.Cuid == current.LastLoginCuid);
            return new
            {
                available = dataDir.Length > 0 && Directory.Exists(dataDir),
                dataDir,
                profileDir = profileRoot,
                activeProfile = settings.SdkActiveProfile ?? string.Empty,
                current = new
                {
                    lastLoginCuid = current?.LastLoginCuid ?? string.Empty,
                    lastLoginName = last?.Username ?? string.Empty,
                    lastLoginKind = last?.Kind ?? string.Empty,
                    accounts = SdkAccountViews(current),
                },
                profiles = new
                {
                    official = BuildSdkProfileStatus(profileRoot, "official"),
                    offline = BuildSdkProfileStatus(profileRoot, "offline"),
                },
            };
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(source, directory);
                Directory.CreateDirectory(Path.Combine(destination, relative));
            }
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(source, file);
                File.Copy(file, Path.Combine(destination, relative), overwrite: true);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private static void SaveSdkProfile(string sdkDir, string profileRoot, string mode)
        {
            string modeDir = Path.Combine(profileRoot, mode);
            string filesDir = Path.Combine(modeDir, "files");
            Directory.CreateDirectory(modeDir);
            string temp = Path.Combine(modeDir, "files.tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyDirectory(sdkDir, temp);
                if (!File.Exists(Path.Combine(temp, "KRSDKUserCache.json")))
                    throw new InvalidOperationException("SDK 数据目录缺少 KRSDKUserCache.json，无法保存账号快照。");
                if (Directory.Exists(filesDir))
                    Directory.Delete(filesDir, recursive: true);
                Directory.Move(temp, filesDir);
                File.WriteAllText(Path.Combine(modeDir, "meta.json"), new JObject
                {
                    ["mode"] = mode,
                    ["savedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                }.ToString(Formatting.Indented));
            }
            finally
            {
                TryDeleteDirectory(temp);
            }
        }

        private static void RestoreSdkProfile(string sdkDir, string profileRoot, string mode)
        {
            string filesDir = Path.Combine(profileRoot, mode, "files");
            if (!File.Exists(Path.Combine(filesDir, "KRSDKUserCache.json")))
                throw new InvalidOperationException($"{(mode == "official" ? "官方" : "离线")} SDK 快照不存在。");
            string? parent = Path.GetDirectoryName(sdkDir);
            if (string.IsNullOrEmpty(parent))
                throw new InvalidOperationException("无法确定 SDK 数据目录父路径。");
            Directory.CreateDirectory(parent);
            string temp = sdkDir + ".gm-restore-" + Guid.NewGuid().ToString("N");
            string backup = sdkDir + ".gm-backup-" + Guid.NewGuid().ToString("N");
            CopyDirectory(filesDir, temp);
            bool movedOld = false;
            try
            {
                if (Directory.Exists(sdkDir))
                {
                    Directory.Move(sdkDir, backup);
                    movedOld = true;
                }
                Directory.Move(temp, sdkDir);
            }
            catch
            {
                if (movedOld && !Directory.Exists(sdkDir) && Directory.Exists(backup))
                {
                    try { Directory.Move(backup, sdkDir); } catch { }
                }
                TryDeleteDirectory(temp);
                throw;
            }
            if (Directory.Exists(backup))
                TryDeleteDirectory(backup);
        }

        private static void WriteXor9Json(string path, JObject json)
        {
            byte[] plain = new UTF8Encoding(false).GetBytes(json.ToString(Formatting.None));
            byte[] encoded = plain.Select(value => (byte)(value ^ 9)).ToArray();
            string temp = path + $".gm-{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(temp, encoded);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        private static bool TryPrepareSdkCacheForMode(string sdkDir, string mode)
        {
            string path = Path.Combine(sdkDir, "KRSDKUserCache.json");
            if (!File.Exists(path))
                return false;
            JObject json;
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                byte[] plain = raw.Select(value => (byte)(value ^ 9)).ToArray();
                json = JObject.Parse(Encoding.UTF8.GetString(plain));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return false;
            }
            if (json["account_list"] is not JArray accounts)
                return false;
            bool Matches(JObject account)
            {
                string token = account.Value<string>("token") ?? string.Empty;
                string loginType = account["loginType"]?.ToString() ?? string.Empty;
                return ClassifySdkAccount(token, loginType) == mode;
            }
            List<JObject> candidates = accounts.OfType<JObject>().Where(Matches).ToList();
            if (candidates.Count == 0)
                return false;
            string lastCuid = json.Value<string>("last_login_cuid") ?? string.Empty;
            JObject chosen = candidates.FirstOrDefault(account => account.Value<string>("cuid") == lastCuid) ?? candidates[0];
            string cuid = chosen.Value<string>("cuid") ?? string.Empty;
            if (cuid.Length == 0)
                return false;
            JObject copy = (JObject)chosen.DeepClone();
            accounts.Remove(chosen);
            accounts.Insert(0, copy);
            json["last_login_cuid"] = cuid;
            try
            {
                WriteXor9Json(path, json);
                string launcherPath = Path.Combine(sdkDir, "KRSDKUserLauncherCache.json");
                if (File.Exists(launcherPath))
                {
                    JArray launcher = JArray.Parse(File.ReadAllText(launcherPath));
                    JObject? entry = launcher.OfType<JObject>().FirstOrDefault(item => item.Value<string>("cuid") == cuid);
                    if (entry is not null)
                    {
                        JObject entryCopy = (JObject)entry.DeepClone();
                        launcher.Remove(entry);
                        launcher.Insert(0, entryCopy);
                        string temp = launcherPath + $".gm-{Guid.NewGuid():N}.tmp";
                        try
                        {
                            File.WriteAllText(temp, launcher.ToString(Formatting.None), new UTF8Encoding(false));
                            File.Move(temp, launcherPath, overwrite: true);
                        }
                        finally
                        {
                            if (File.Exists(temp))
                                File.Delete(temp);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return false;
            }
            return true;
        }

        private static object SwitchSdkProfile(string gamePath, string mode)
        {
            string dataDir = ResolveSdkDataDir(gamePath);
            string profileRoot = SdkProfileRoot();
            if (dataDir.Length == 0)
                return new { switched = false, bootstrapped = false, restored = false, activeProfile = mode, message = "未找到 CN KRSDK 配置，跳过 SDK 缓存切换。" };
            if (!Directory.Exists(dataDir))
                return new { switched = false, bootstrapped = false, restored = false, activeProfile = mode, message = "SDK 数据目录不存在，跳过缓存切换。" };

            GameSettings settings = LoadGameSettings();
            SdkCacheInfo? currentInfo = ReadSdkCache(dataDir);
            string currentLastCuid = currentInfo?.LastLoginCuid ?? string.Empty;
            SdkAccountInfo? currentLast = string.IsNullOrEmpty(currentLastCuid)
                ? null
                : currentInfo?.Accounts.FirstOrDefault(account => account.Cuid == currentLastCuid);
            // Save using the account actually active in the cache, not the stored mode:
            // the user may have launched the official client outside GM in the meantime.
            if (currentLast?.Kind is "official" or "offline")
                SaveSdkProfile(dataDir, profileRoot, currentLast.Kind);

            string targetFiles = Path.Combine(profileRoot, mode, "files");
            bool restored = false;
            bool bootstrapped = false;
            bool targetHasAccount = ReadSdkCache(targetFiles)?.Accounts.Any(account => account.Kind == mode) == true;
            if (targetHasAccount)
            {
                RestoreSdkProfile(dataDir, profileRoot, mode);
                restored = true;
            }
            else if (TryPrepareSdkCacheForMode(dataDir, mode))
            {
                SaveSdkProfile(dataDir, profileRoot, mode);
                bootstrapped = true;
            }
            if ((restored || bootstrapped) && TryPrepareSdkCacheForMode(dataDir, mode))
                SaveSdkProfile(dataDir, profileRoot, mode);

            settings = LoadGameSettings();
            settings.SdkActiveProfile = mode;
            SaveGameSettings(settings);
            string modeName = mode == "official" ? "官方" : "离线";
            string message = restored
                ? $"已切换到{modeName} SDK 缓存快照。"
                : bootstrapped
                    ? $"已从当前缓存生成{modeName} SDK 缓存快照并切换。"
                    : $"未找到{modeName}账号缓存，保留当前 SDK 缓存（首次可能需要登录一次）。";
            return new { switched = restored || bootstrapped, bootstrapped, restored, activeProfile = mode, message };
        }
    }
}
