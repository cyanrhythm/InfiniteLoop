using System.Diagnostics;
using System.Security.Cryptography;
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
            public string GamePath { get; init; } = string.Empty;
            public string PatchDir { get; init; } = string.Empty;
        }

        private sealed record PatchTarget(string RelativePath, string SourceName);

        private sealed record GameProcessInfo(int Pid, string Name);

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
            GameSettings next = new()
            {
                GamePath = (body.ContainsKey("gamePath") ? body.Value<string>("gamePath") ?? string.Empty : current.GamePath).Trim(),
                PatchDir = (body.ContainsKey("patchDir") ? body.Value<string>("patchDir") ?? string.Empty : current.PatchDir).Trim(),
            };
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
                settings = new GameSettings
                {
                    GamePath = (body.ContainsKey("gamePath") ? body.Value<string>("gamePath") ?? string.Empty : settings.GamePath).Trim(),
                    PatchDir = (body.ContainsKey("patchDir") ? body.Value<string>("patchDir") ?? string.Empty : settings.PatchDir).Trim(),
                };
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
            lock (GameOperationLock)
            {
                stopped = KillGameProcesses();
                applied = ApplyPatchLocked(gamePath, patchDir);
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
            List<string> restored;
            lock (GameOperationLock)
            {
                if (ListGameProcesses().Count > 0)
                    throw new InvalidOperationException("游戏正在运行（PGR.exe），请先停止游戏再还原补丁。");
                restored = RestorePatchLocked(gamePath);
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
    }
}
