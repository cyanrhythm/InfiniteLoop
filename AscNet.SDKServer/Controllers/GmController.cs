using System.Net;
using System.Net.Sockets;
using System.Text;
using AscNet.Common.Database;
using AscNet.Common.MsgPack;
using AscNet.Common.Util;
using AscNet.GameServer;
using AscNet.GameServer.Commands;
using AscNet.GameServer.Handlers;
using AscNet.Table.V2.share.character;
using AscNet.Table.V2.share.equip;
using AscNet.Table.V2.share.fashion;
using AscNet.Table.V2.share.guide;
using AscNet.Table.V2.share.headportrait;
using AscNet.Table.V2.share.item;
using AscNet.Table.V2.share.photomode;
using AscNet.Table.V2.share.player;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AscNet.SDKServer.Controllers
{
    /// <summary>
    /// Local web GM console and JSON API. All state is read from MongoDB and
    /// authoritative tables; mutations go through the game's existing models,
    /// commands, or reward paths and are recorded in the gm_audit collection.
    /// </summary>
    internal sealed partial class GmController : IRegisterable
    {
        private static readonly Lazy<Dictionary<int, ItemTable>> ItemsById = new(() =>
            TableReaderV2.Parse<ItemTable>().GroupBy(row => row.Id).ToDictionary(group => group.Key, group => group.First()));
        private static readonly Lazy<Dictionary<int, CharacterTable>> CharactersById = new(() =>
            TableReaderV2.Parse<CharacterTable>().GroupBy(row => row.Id).ToDictionary(group => group.Key, group => group.First()));
        private static readonly Lazy<Dictionary<int, EquipTable>> EquipsById = new(() =>
            TableReaderV2.Parse<EquipTable>().GroupBy(row => row.Id).ToDictionary(group => group.Key, group => group.First()));
        private static readonly Lazy<Dictionary<int, string>> ItemZhNames = new(() =>
            TableReaderV2.Parse<ItemZhTable>()
                .Where(row => !string.IsNullOrWhiteSpace(row.Name))
                .GroupBy(row => row.Id)
                .ToDictionary(group => group.Key, group => group.First().Name));

        private static string ItemDisplayName(int id, ItemTable? table = null) =>
            ItemZhNames.Value.TryGetValue(id, out string? zh) && !string.IsNullOrWhiteSpace(zh)
                ? zh
                : table?.Name ?? $"Item {id}";

        public static void Register(WebApplication app)
        {
            app.MapGet("/gm", ServePage);

            app.MapGet("/api/gm/overview", (HttpContext ctx) => Guarded(ctx, () => Overview()));
            app.MapGet("/api/gm/players", (HttpContext ctx) => Guarded(ctx, () => PlayerList(ctx.Request.Query["q"].ToString())));
            app.MapGet("/api/gm/player/{uid:long}", (HttpContext ctx, long uid) => Guarded(ctx, () => PlayerDetail(uid)));
            app.MapGet("/api/gm/catalog/items", (HttpContext ctx) =>
                Guarded(ctx, () => ItemCatalog(ctx.Request.Query["q"].ToString(), ParseInt(ctx.Request.Query["limit"].ToString(), 60))));
            app.MapPost("/api/gm/command", (HttpContext ctx) =>
                Guarded(ctx, () => ExecuteCommandRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/action", (HttpContext ctx) =>
                Guarded(ctx, () => ExecuteActionRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/item", (HttpContext ctx) =>
                Guarded(ctx, () => EditItemRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/mail", (HttpContext ctx) =>
                Guarded(ctx, () => SendMailRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/player/update", (HttpContext ctx) =>
                Guarded(ctx, () => UpdatePlayerRequest(ctx).GetAwaiter().GetResult()));
            app.MapGet("/api/gm/sessions", (HttpContext ctx) => Guarded(ctx, () => Sessions()));
            app.MapPost("/api/gm/kick", (HttpContext ctx) =>
                Guarded(ctx, () => KickRequest(ctx).GetAwaiter().GetResult()));
            app.MapGet("/api/gm/audit", (HttpContext ctx) =>
                Guarded(ctx, () => AuditList(ParseInt(ctx.Request.Query["limit"].ToString(), 100))));
            app.MapGet("/api/gm/logs", (HttpContext ctx) =>
                Guarded(ctx, () => ReadLog(ctx.Request.Query["file"].ToString(), ParseInt(ctx.Request.Query["lines"].ToString(), 200))));
            app.MapGet("/api/gm/backups", (HttpContext ctx) =>
                Guarded(ctx, () => ListBackups(ctx.Request.Query["uid"].ToString())));
            app.MapPost("/api/gm/backup", (HttpContext ctx) =>
                Guarded(ctx, () => CreateBackupRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/backup/restore", (HttpContext ctx) =>
                Guarded(ctx, () => RestoreBackupRequest(ctx).GetAwaiter().GetResult()));
            app.MapGet("/api/gm/settings", (HttpContext ctx) => Guarded(ctx, () => GetGameSettings(ctx)));
            app.MapPost("/api/gm/settings", (HttpContext ctx) =>
                Guarded(ctx, () => SaveGameSettingsRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/game/launch", (HttpContext ctx) =>
                Guarded(ctx, () => LaunchGameRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/game/launch-official", (HttpContext ctx) =>
                Guarded(ctx, () => LaunchOfficialGameRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/game/stop", (HttpContext ctx) =>
                Guarded(ctx, () => StopGameRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/game/patch", (HttpContext ctx) =>
                Guarded(ctx, () => ApplyPatchRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/game/restore", (HttpContext ctx) =>
                Guarded(ctx, () => RestorePatchRequest(ctx).GetAwaiter().GetResult()));
            app.MapPost("/api/gm/server/stop", (HttpContext ctx) =>
                Guarded(ctx, () => StopServerRequest(ctx)));
        }

        // ---- access control and response helpers ----

        private static string? AdminKey(HttpContext ctx) =>
            ctx.Request.Headers.TryGetValue(PublicHostingPolicy.AdminApiKeyHeaderName, out var values) && values.Count == 1
                ? values[0]
                : null;

        private static bool IsAuthorized(HttpContext ctx)
        {
            if (PublicHostingPolicy.HasAdminApiKey)
                return PublicHostingPolicy.IsValidAdminApiKey(AdminKey(ctx));
            if (PublicHostingPolicy.IsPublicMode)
                return false;
            IPAddress? remote = ctx.Connection.RemoteIpAddress;
            if (remote is null)
                return false;
            remote = remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote;
            return IPAddress.IsLoopback(remote);
        }

        private static IResult Deny() => Json(new { ok = false, error = "Forbidden" }, StatusCodes.Status403Forbidden);

        private static IResult Guarded(HttpContext ctx, Func<IResult> action)
        {
            if (!IsAuthorized(ctx))
                return Deny();
            try
            {
                return action();
            }
            catch (Exception ex)
            {
                return Json(new { ok = false, error = ex.Message }, StatusCodes.Status400BadRequest);
            }
        }

        private static IResult Json(object data, int statusCode = StatusCodes.Status200OK) =>
            Results.Text(Newtonsoft.Json.JsonConvert.SerializeObject(data), "application/json; charset=utf-8", Encoding.UTF8, statusCode);

        private static int ParseInt(string? value, int fallback) =>
            int.TryParse(value, out int parsed) ? parsed : fallback;

        private static long ParseLong(string? value, long fallback) =>
            long.TryParse(value, out long parsed) ? parsed : fallback;

        private static async Task<JObject?> ReadJson(HttpContext ctx)
        {
            if (ctx.Request.ContentLength is > 1024 * 1024)
                return null;
            using StreamReader reader = new(ctx.Request.Body, Encoding.UTF8);
            string text = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(text))
                return new JObject();
            try
            {
                return JObject.Parse(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static JToken BsonToJson(BsonDocument document) =>
            JToken.Parse(document.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson }));

        private static void Audit(HttpContext ctx, string action, long uid, string detail)
        {
            try
            {
                AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_audit").InsertOne(new BsonDocument
                {
                    ["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    ["action"] = action,
                    ["uid"] = uid,
                    ["detail"] = detail.Length > 2000 ? detail[..2000] : detail,
                    ["remote"] = ctx.Connection.RemoteIpAddress?.ToString() ?? string.Empty
                });
            }
            catch
            {
                // Auditing must not break the mutation it describes.
            }
        }

        private static IResult ServePage()
        {
            string[] candidates =
            [
                Path.Combine(Directory.GetCurrentDirectory(), "Gm", "index.html"),
                Path.Combine(AppContext.BaseDirectory, "Gm", "index.html"),
                Path.Combine(Directory.GetCurrentDirectory(), "Resources", "Gm", "index.html"),
                Path.Combine(Directory.GetCurrentDirectory(), "..", "Resources", "Gm", "index.html"),
            ];
            string? path = candidates.FirstOrDefault(File.Exists);
            if (path is null)
                return Results.Text("GM console page is missing (Resources/Gm/index.html).", "text/plain; charset=utf-8", Encoding.UTF8, StatusCodes.Status404NotFound);
            return Results.Text(File.ReadAllText(path), "text/html; charset=utf-8");
        }

        // ---- player workspace: live session or detached offline session ----

        private sealed class PlayerWorkspace : IDisposable
        {
            public Session Session { get; }
            public bool Online { get; }
            private readonly TcpListener? listener;
            private readonly TcpClient? clientSide;
            private readonly TcpClient? serverSide;
            private readonly CancellationTokenSource? drainCts;

            private PlayerWorkspace(Session session, bool online, TcpListener? listener, TcpClient? clientSide, TcpClient? serverSide, CancellationTokenSource? drainCts)
            {
                Session = session;
                Online = online;
                this.listener = listener;
                this.clientSide = clientSide;
                this.serverSide = serverSide;
                this.drainCts = drainCts;
            }

            public static PlayerWorkspace Open(long uid)
            {
                Session? live = Server.Instance.SessionFromUID(uid);
                if (live is not null && live.IsAuthenticated)
                    return new PlayerWorkspace(live, true, null, null, null, null);

                Player player = Player.TryFromPlayerId(uid)
                    ?? throw new InvalidOperationException($"Player {uid} does not exist.");
                Character character = Character.FromUid(uid, player.GatherRewards);
                Stage stage = Stage.FromUid(uid);
                Inventory inventory = Inventory.FromUid(uid);

                TcpListener listener = new(IPAddress.Loopback, 0);
                listener.Start();
                TcpClient clientSide = new(AddressFamily.InterNetwork);
                clientSide.Connect((IPEndPoint)listener.LocalEndpoint);
                TcpClient serverSide = listener.AcceptTcpClient();
                Session session = new($"gm-{uid}-{Guid.NewGuid():N}", serverSide);
                session.Authenticate(player, character, stage, inventory);
                CancellationTokenSource cts = new();
                _ = Task.Run(() =>
                {
                    try
                    {
                        byte[] buffer = new byte[16384];
                        Stream stream = clientSide.GetStream();
                        while (!cts.IsCancellationRequested && stream.Read(buffer, 0, buffer.Length) > 0) { }
                    }
                    catch
                    {
                    }
                });
                return new PlayerWorkspace(session, false, listener, clientSide, serverSide, cts);
            }

            public bool RunLocked(Action action)
            {
                if (!Online)
                {
                    action();
                    return true;
                }
                return Session.TryExecuteLocked(action);
            }

            public void SaveAll()
            {
                try { Session.player.Save(); } catch { }
                try { Session.character.Save(); } catch { }
                try { Session.stage.Save(); } catch { }
                try { Session.inventory.Save(); } catch { }
            }

            public void Dispose()
            {
                if (Online)
                    return;
                try { drainCts?.Cancel(); } catch { }
                try { clientSide?.Close(); } catch { }
                try { serverSide?.Close(); } catch { }
                try { listener?.Stop(); } catch { }
                try { drainCts?.Dispose(); } catch { }
            }
        }

        // ---- overview, players, player detail ----

        private static IResult Overview()
        {
            var accounts = Account.collection.CountDocuments(FilterDefinition<Account>.Empty);
            var players = Player.collection.CountDocuments(FilterDefinition<Player>.Empty);
            var characters = Character.collection.CountDocuments(FilterDefinition<Character>.Empty);
            var inventories = Inventory.collection.CountDocuments(FilterDefinition<Inventory>.Empty);
            var policies = AscNet.Common.Common.config.Launcher;
            var game = AscNet.Common.Common.config.GameServer;
            var db = AscNet.Common.Common.config.Database;
            string version = typeof(SDKServer).Assembly.GetName().Version?.ToString() ?? "unknown";
            var sessionRows = OnlineSessions();
            return Json(new
            {
                ok = true,
                server = new
                {
                    version,
                    gameListening = Server.Instance.IsListening,
                    gameHost = game.Host,
                    gamePort = game.Port,
                    databaseHost = db.Host,
                    databasePort = db.Port,
                    databaseName = db.Name,
                    maintenance = policies.Maintenance,
                    maintenanceMessage = policies.Message ?? string.Empty,
                },
                stats = new
                {
                    accounts,
                    players,
                    characters,
                    inventories,
                    online = sessionRows.Count,
                    items = ItemsById.Value.Count,
                    characterTemplates = CharactersById.Value.Count,
                    equipTemplates = EquipsById.Value.Count,
                },
                sessions = sessionRows,
            });
        }

        private static List<object> OnlineSessions()
        {
            List<object> rows = [];
            foreach (Session session in Server.Instance.Sessions.Values)
            {
                if (!session.IsAuthenticated)
                    continue;
                Player? player = session.player;
                if (player is null)
                    continue;
                string endpoint = string.Empty;
                try { endpoint = session.client.Client.RemoteEndPoint?.ToString() ?? string.Empty; } catch { }
                rows.Add(new
                {
                    sessionId = session.id,
                    uid = player.PlayerData.Id,
                    name = player.PlayerData.Name,
                    level = player.PlayerData.Level,
                    endpoint,
                });
            }
            return rows;
        }

        private static IResult PlayerList(string query)
        {
            List<Account> accounts = Account.collection.Find(FilterDefinition<Account>.Empty).ToList();
            var rawPlayers = AscNet.Common.Common.db.GetCollection<BsonDocument>("players")
                .Find(FilterDefinition<BsonDocument>.Empty)
                .Project(Builders<BsonDocument>.Projection
                    .Include("player_data._id")
                    .Include("player_data.Name")
                    .Include("player_data.Level")
                    .Include("player_data.LastLoginTime"))
                .ToList();
            Dictionary<long, BsonDocument> playerInfo = new();
            foreach (BsonDocument doc in rawPlayers)
            {
                if (doc.TryGetValue("player_data", out BsonValue value) && value is BsonDocument data
                    && data.TryGetValue("_id", out BsonValue id) && (id.IsInt64 || id.IsInt32))
                    playerInfo[id.ToInt64()] = data;
            }
            HashSet<long> online = OnlineSessions().Select(row =>
            {
                JObject obj = JObject.FromObject(row);
                return obj.Value<long>("uid");
            }).ToHashSet();
            string q = query.Trim();
            List<object> rows = [];
            foreach (Account account in accounts.OrderBy(a => a.Uid))
            {
                if (q.Length > 0
                    && !account.Username.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && !account.Uid.ToString().Contains(q, StringComparison.Ordinal))
                    continue;
                BsonDocument? info = playerInfo.GetValueOrDefault(account.Uid);
                string name = info is not null && info.TryGetValue("Name", out BsonValue? nameValue) ? nameValue?.ToString() ?? string.Empty : string.Empty;
                long level = info is not null && info.TryGetValue("Level", out BsonValue levelValue) && (levelValue.IsInt64 || levelValue.IsInt32) ? levelValue.ToInt64() : 0;
                long lastLogin = info is not null && info.TryGetValue("LastLoginTime", out BsonValue loginValue) && (loginValue.IsInt64 || loginValue.IsInt32) ? loginValue.ToInt64() : 0;
                rows.Add(new
                {
                    uid = account.Uid,
                    username = account.Username,
                    name,
                    level,
                    lastLogin,
                    online = online.Contains(account.Uid),
                    hasPlayer = info is not null,
                });
            }
            return Json(new { ok = true, players = rows });
        }

        private static IResult PlayerDetail(long uid)
        {
            Account? account = Account.FromUID(uid);
            Player? player = Player.TryFromPlayerId(uid);
            if (account is null && player is null)
                return Json(new { ok = false, error = $"Player {uid} does not exist." }, StatusCodes.Status404NotFound);
            if (player is null)
                return Json(new
                {
                    ok = true,
                    account = new { uid = account!.Uid, username = account.Username },
                    player = (object?)null,
                    online = false,
                    message = "账号存在，但尚未创建角色存档（首次登录后创建）。",
                });

            Character? character = Character.collection.Find(x => x.Uid == uid).FirstOrDefault();
            Stage? stage = Stage.collection.Find(x => x.Uid == uid).FirstOrDefault();
            Inventory? inventory = Inventory.collection.Find(x => x.Uid == uid).FirstOrDefault();
            bool online = Server.Instance.SessionFromUID(uid) is not null;
            var itemRows = new List<object>();
            if (inventory is not null)
            {
                foreach (Item item in inventory.Items.Where(i => i.Count > 0 && Inventory.IsValidClientItemId(i.Id)).OrderBy(i => i.Id))
                {
                    ItemsById.Value.TryGetValue(item.Id, out ItemTable? table);
                    itemRows.Add(new
                    {
                        id = item.Id,
                        name = ItemDisplayName(item.Id, table),
                        enName = table?.Name ?? string.Empty,
                        count = item.Count,
                        maxCount = Inventory.GetMaxCount(table),
                        quality = table?.Quality ?? 0,
                    });
                }
            }
            var characterRows = new List<object>();
            if (character is not null)
            {
                foreach (CharacterData row in character.Characters.OrderBy(c => c.Id))
                {
                    CharactersById.Value.TryGetValue((int)row.Id, out CharacterTable? template);
                    characterRows.Add(new
                    {
                        id = row.Id,
                        name = template?.Name ?? $"Character {row.Id}",
                        level = row.Level,
                        quality = row.Quality,
                        star = row.Star,
                        grade = row.Grade,
                        trust = row.TrustLv,
                        liberate = row.LiberateLv,
                        skills = row.SkillList.Count,
                        enhances = row.EnhanceSkillList.Count,
                        equips = character.Equips.Count(e => e.CharacterId == (int)row.Id),
                    });
                }
            }
            var equipRows = new List<object>();
            if (character is not null)
            {
                foreach (EquipData equip in character.Equips.OrderBy(e => e.Id))
                {
                    EquipsById.Value.TryGetValue((int)equip.TemplateId, out EquipTable? template);
                    equipRows.Add(new
                    {
                        id = equip.Id,
                        templateId = equip.TemplateId,
                        name = template?.Name ?? $"Equip {equip.TemplateId}",
                        site = template?.Site ?? 0,
                        star = template?.Star ?? 0,
                        level = equip.Level,
                        breakthrough = equip.Breakthrough,
                        characterId = equip.CharacterId,
                        overrun = equip.WeaponOverrunData?.Level ?? 0,
                        resonance = equip.ResonanceInfo?.Count ?? 0,
                    });
                }
            }
            int passedStages = stage?.Stages?.Values.Count(s => s.Passed) ?? 0;
            int totalStages = stage?.Stages?.Count ?? 0;
            return Json(new
            {
                ok = true,
                online,
                account = new { uid = account?.Uid ?? uid, username = account?.Username ?? string.Empty },
                player = new
                {
                    uid = player.PlayerData.Id,
                    name = player.PlayerData.Name,
                    level = player.PlayerData.Level,
                    honorLevel = player.PlayerData.HonorLevel,
                    sign = player.PlayerData.Sign,
                    createTime = player.PlayerData.CreateTime,
                    lastLoginTime = player.PlayerData.LastLoginTime,
                    guides = player.PlayerData.GuideData?.Count ?? 0,
                    communications = player.PlayerData.Communications?.Count ?? 0,
                    headPortraits = player.HeadPortraits?.Count ?? 0,
                    backgrounds = player.OwnedBackgroundIds?.Count ?? 0,
                    mainUiSkins = player.OwnedMainUiSkinIds?.Count ?? 0,
                    mails = player.Mails?.Count ?? 0,
                    claimedTasks = player.MissionProgress?.ClaimedTaskIds?.Count ?? 0,
                    stagesPassed = passedStages,
                    stagesKnown = totalStages,
                    fashions = character?.Fashions?.Count(f => !f.IsLock) ?? 0,
                    weaponFashions = character?.WeaponFashions?.Count ?? 0,
                    ownableCharacters = CharactersById.Value.Count,
                },
                inventory = itemRows,
                characters = characterRows,
                equips = equipRows,
            });
        }

        private static IResult ItemCatalog(string query, int limit)
        {
            limit = Math.Clamp(limit, 1, 200);
            string q = query.Trim();
            IEnumerable<ItemTable> rows = ItemsById.Value.Values;
            if (q.Length > 0)
            {
                if (int.TryParse(q, out int id))
                    rows = rows.Where(row => row.Id == id
                        || row.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || ItemDisplayName(row.Id, row).Contains(q, StringComparison.OrdinalIgnoreCase));
                else
                    rows = rows.Where(row => row.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || ItemDisplayName(row.Id, row).Contains(q, StringComparison.OrdinalIgnoreCase));
            }
            var items = rows.OrderBy(row => row.Id).Take(limit).Select(row => new
            {
                id = row.Id,
                name = ItemDisplayName(row.Id, row),
                enName = row.Name,
                itemType = row.ItemType,
                quality = row.Quality,
                maxCount = Inventory.GetMaxCount(row),
                valid = Inventory.IsValidClientItemId(row.Id),
            }).ToList();
            return Json(new { ok = true, items, total = ItemsById.Value.Count });
        }

        // ---- item / mail / player edits ----

        private static string RunCommand(Session session, string name, params string[] args)
        {
            Command? cmd = CommandFactory.CreateCommand(name, session, args);
            if (cmd is null)
                throw new InvalidOperationException($"Unknown command /{name}");
            string label = $"/{name}" + (args.Length > 0 ? " " + string.Join(' ', args) : string.Empty);
            try
            {
                cmd.Execute();
                return $"{label}: ok";
            }
            catch (CommandMessageCallbackException ex)
            {
                return $"{label}: {ex.Message}";
            }
        }

        private static async Task<IResult> ExecuteCommandRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            string command = (body.Value<string>("command") ?? string.Empty).Trim().TrimStart('/');
            if (uid <= 0 || command.Length == 0)
                return Json(new { ok = false, error = "uid 和 command 必填。" }, StatusCodes.Status400BadRequest);
            string[] args = body["args"] is JArray array
                ? array.Select(token => token.ToString()).Where(value => value.Length > 0).ToArray()
                : (body.Value<string>("args") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            using PlayerWorkspace workspace = PlayerWorkspace.Open(uid);
            string result = string.Empty;
            bool ran = workspace.RunLocked(() => result = RunCommand(workspace.Session, command, args));
            if (!ran)
                return Json(new { ok = false, error = "Player session is busy." });
            workspace.SaveAll();
            Audit(ctx, "command", uid, $"/{command} {string.Join(' ', args)} => {result}");
            return Json(new { ok = true, message = result, online = workspace.Online });
        }

        private static async Task<IResult> ExecuteActionRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            string action = (body.Value<string>("action") ?? string.Empty).Trim().ToLowerInvariant();
            if (uid <= 0 || action.Length == 0)
                return Json(new { ok = false, error = "uid 和 action 必填。" }, StatusCodes.Status400BadRequest);
            using PlayerWorkspace workspace = PlayerWorkspace.Open(uid);
            string result = string.Empty;
            bool ran = workspace.RunLocked(() => result = ExecuteAction(workspace.Session, action));
            if (!ran)
                return Json(new { ok = false, error = "Player session is busy." });
            workspace.SaveAll();
            Audit(ctx, $"action:{action}", uid, result);
            return Json(new { ok = true, message = result, online = workspace.Online });
        }

        private static string ExecuteAction(Session session, string action)
        {
            switch (action)
            {
                case "characters-all": return RunCommand(session, "character", "add", "all");
                case "characters-max": return RunCommand(session, "character", "max", "all");
                case "characters-max-gear": return RunCommand(session, "character", "max", "all", "gear");
                case "weapons-all": return GrantAllWeapons(session);
                case "weapons-max": return MaxAllWeapons(session);
                case "coating-all": return RunCommand(session, "coating", "unlock", "all");
                case "portraits-all": return RunCommand(session, "unlock", "portrait", "all");
                case "scenes-all": return UnlockAllScenesAndSkins(session);
                case "level-max": return RunCommand(session, "level", "max");
                case "stages-all": return RunCommand(session, "stage", "all");
                case "items-max": return RunCommand(session, "item", "add", "all", "max");
                case "guides-skip": return SkipCommonGuides(session);
                case "newbie-tasks": return GmTaskActions.CompleteNoviceTasks(session);
                case "exclusive-cubs": return GmPartnerActions.GrantExclusivePartnersMaxed(session);
                case "weapon-resonances": return GmEquipActions.ApplyStandardWeaponResonances(session);
                case "all-content": return RunAllContent(session);
                default: throw new InvalidOperationException($"Unknown action '{action}'.");
            }
        }

        private static string GrantAllWeapons(Session session)
        {
            List<EquipTable> rows = TableReaderV2.Parse<EquipTable>()
                .Where(row => Character.IsOwnableEquipTemplate(row) && row.Site == 0)
                .ToList();
            HashSet<uint> owned = session.character.Equips.Select(equip => equip.TemplateId).ToHashSet();
            List<EquipData> added = [];
            foreach (EquipTable row in rows)
            {
                if (!owned.Add((uint)row.Id))
                    continue;
                EquipData? equip = session.character.AddEquip((uint)row.Id);
                if (equip is not null)
                    added.Add(equip);
            }
            if (added.Count > 0)
            {
                session.character.Save();
                session.SendPush(new NotifyEquipDataList { EquipDataList = added });
            }
            return $"已发放 {added.Count} 把武器（共 {rows.Count} 个可拥有武器模板）。";
        }

        private static string MaxAllWeapons(Session session)
        {
            Dictionary<uint, int> maxBreakthrough = TableReaderV2.Parse<EquipBreakThroughTable>()
                .GroupBy(row => (uint)row.EquipId)
                .ToDictionary(group => group.Key, group => group.Max(row => row.Times));
            List<WeaponOverrunTable> overrunRows = TableReaderV2.Parse<WeaponOverrunTable>().ToList();
            List<EquipData> changed = [];
            foreach (EquipData equip in session.character.Equips)
            {
                EquipTable? row = Character.ResolveEquipTemplate(equip.TemplateId);
                if (row is not { Site: 0 })
                    continue;
                if (!maxBreakthrough.TryGetValue(equip.TemplateId, out int maxBt))
                    continue;
                EquipBreakThroughTable? step = Character.ResolveEquipBreakThrough(equip.TemplateId, maxBt);
                if (step is null)
                    continue;
                int maxOverrun = 0;
                if (row.WeaponSkillId > 0)
                {
                    HashSet<int> levels = overrunRows
                        .Where(r => r.WeaponId == equip.TemplateId && (r.CharacterId == 0 || r.CharacterId == equip.CharacterId))
                        .Select(r => r.Level)
                        .ToHashSet();
                    while (levels.Contains(maxOverrun + 1))
                        maxOverrun++;
                }
                if (equip.Breakthrough != step.Times || equip.Level != step.LevelLimit)
                    equip.Exp = 0;
                equip.Breakthrough = step.Times;
                equip.Level = step.LevelLimit;
                equip.IsRecycle = false;
                if (maxOverrun > 0)
                {
                    equip.WeaponOverrunData ??= new();
                    equip.WeaponOverrunData.ActiveSuits ??= [];
                    equip.WeaponOverrunData.Level = Math.Max(equip.WeaponOverrunData.Level, maxOverrun);
                }
                changed.Add(equip);
            }
            session.character.Save();
            if (changed.Count > 0)
                session.SendPush(new NotifyEquipDataList { EquipDataList = changed });
            return $"已升满 {changed.Count} 把武器（突破/等级/超频按表上限）。";
        }

        private static string UnlockAllScenesAndSkins(Session session)
        {
            string sceneMessage = RunCommand(session, "scene", "unlock", "all");
            HashSet<int> backgrounds = TableReaderV2.Parse<BackgroundTable>()
                .Where(row => row.Id > 0 && (row.IsFree == 1 || session.player.OwnedBackgroundIds?.Contains(row.Id) == true))
                .Select(row => row.Id)
                .ToHashSet();
            session.player.OwnedMainUiSkinIds ??= [];
            HashSet<int> ownedSkins = session.player.OwnedMainUiSkinIds.ToHashSet();
            List<int> addedSkins = [];
            foreach (MainUiSkinTable skin in TableReaderV2.Parse<MainUiSkinTable>().Where(row => row.Id > 0))
            {
                if (skin.LinkBackground > 0 && !backgrounds.Contains(skin.LinkBackground))
                    continue;
                if (ownedSkins.Add(skin.Id))
                    addedSkins.Add(skin.Id);
            }
            if (addedSkins.Count > 0)
            {
                session.player.OwnedMainUiSkinIds.AddRange(addedSkins);
                session.player.OwnedMainUiSkinIds.Sort();
                session.player.Save();
                foreach (int id in addedSkins)
                    session.SendPush(new NotifyAddMainUiSkin { MainUiSkinId = id });
            }
            return $"{sceneMessage}\n已解锁 {addedSkins.Count} 个界面涂装（共拥有 {session.player.OwnedMainUiSkinIds.Count} 个）。";
        }

        private static string SkipCommonGuides(Session session)
        {
            session.player.PlayerData.GuideData ??= [];
            HashSet<long> completed = session.player.PlayerData.GuideData.ToHashSet();
            List<long> added = [];
            foreach (GuideGroupTable guide in TableReaderV2.Parse<GuideGroupTable>().Where(row => row.Ignore == 0 && row.RewardId == 0))
                if (completed.Add(guide.Id))
                    added.Add(guide.Id);
            if (added.Count > 0)
            {
                session.player.PlayerData.GuideData.AddRange(added);
                session.player.Save();
                foreach (long id in added)
                    session.SendPush(new NotifyGuide { GuideGroupId = (int)id });
            }
            return $"已补齐 {added.Count} 个通用引导（当前共 {session.player.PlayerData.GuideData.Count} 个）。";
        }

        private static string RunAllContent(Session session)
        {
            List<string> parts = [];
            void Add(string label, Func<string> run)
            {
                try { parts.Add($"[{label}] {run()}"); }
                catch (Exception ex) { parts.Add($"[{label}] 失败: {ex.Message}"); }
            }
            Add("角色全部发放", () => ExecuteAction(session, "characters-all"));
            Add("武器全部发放", () => ExecuteAction(session, "weapons-all"));
            Add("角色满级+推荐装备", () => ExecuteAction(session, "characters-max-gear"));
            Add("已穿戴装备升满", () => RunCommand(session, "equip", "max", "all"));
            Add("武器全部升满", () => ExecuteAction(session, "weapons-max"));
            Add("角色技能上限刷新", () => ExecuteAction(session, "characters-max"));
            Add("涂装全部解锁", () => ExecuteAction(session, "coating-all"));
            Add("头像与头像框", () => ExecuteAction(session, "portraits-all"));
            Add("场景与界面涂装", () => ExecuteAction(session, "scenes-all"));
            Add("等级拉满", () => ExecuteAction(session, "level-max"));
            Add("主线全通", () => ExecuteAction(session, "stages-all"));
            Add("跳过通用引导", () => ExecuteAction(session, "guides-skip"));
            Add("新手任务全完成", () => ExecuteAction(session, "newbie-tasks"));
            Add("专属辅助机", () => ExecuteAction(session, "exclusive-cubs"));
            Add("武器共鸣", () => ExecuteAction(session, "weapon-resonances"));
            return string.Join("\n", parts);
        }

        private static async Task<IResult> EditItemRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            int itemId = body.Value<int?>("itemId") ?? 0;
            long count = body.Value<long?>("count") ?? 0;
            string mode = (body.Value<string>("mode") ?? "add").Trim().ToLowerInvariant();
            if (uid <= 0 || itemId <= 0 || !ItemsById.Value.TryGetValue(itemId, out ItemTable? table))
                return Json(new { ok = false, error = "玩家或道具 ID 无效。" });
            if (!Inventory.IsValidClientItemId(itemId))
                return Json(new { ok = false, error = $"道具 {itemId} 不是客户端道具。" });
            if (count < 0)
                return Json(new { ok = false, error = "数量不能为负数。" });
            long max = Inventory.GetMaxCount(table);
            using PlayerWorkspace workspace = PlayerWorkspace.Open(uid);
            long after = 0;
            string result = string.Empty;
            bool ran = workspace.RunLocked(() =>
            {
                Inventory inventory = workspace.Session.inventory;
                Item? existing = inventory.Items.FirstOrDefault(item => item.Id == itemId);
                long current = existing?.Count ?? 0;
                long target = mode switch
                {
                    "add" => Math.Min(max, current + count),
                    "remove" => Math.Max(0, current - count),
                    "set" => Math.Min(max, count),
                    _ => throw new InvalidOperationException("mode 仅支持 add/remove/set。"),
                };
                long delta = target - current;
                Item item = inventory.Do(itemId, (int)Math.Clamp(delta, int.MinValue, int.MaxValue));
                if (target <= 0)
                {
                    inventory.Items.RemoveAll(entry => entry.Id == itemId);
                    inventory.InvalidateItemIndex();
                    item.Count = 0;
                }
                after = item.Count;
                inventory.Save();
                workspace.Session.SendPush(new NotifyItemDataList { ItemDataList = [item] });
                result = $"道具 {itemId} {ItemDisplayName(itemId, table)}: {current} -> {after}";
            });
            if (!ran)
                return Json(new { ok = false, error = "Player session is busy." });
            Audit(ctx, "item", uid, $"{mode} {itemId} {count} => {after}");
            return Json(new { ok = true, message = result, itemId, count = after, maxCount = max });
        }

        private static async Task<IResult> SendMailRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            string title = (body.Value<string>("title") ?? string.Empty).Trim();
            string content = (body.Value<string>("content") ?? string.Empty).Trim();
            string sender = (body.Value<string>("sender") ?? "InfiniteLoop GM").Trim();
            if (uid <= 0 || title.Length == 0 || content.Length == 0)
                return Json(new { ok = false, error = "玩家、标题和内容必填。" });
            if (title.Length > 100 || content.Length > 4000 || sender.Length > 40 || title.Any(char.IsControl) || sender.Any(char.IsControl))
                return Json(new { ok = false, error = "标题/内容/发件人过长或包含控制字符。" });
            List<PlayerMailRewardGoods> goods = [];
            if (body["attachments"] is JArray attachments)
            {
                if (attachments.Count > 5)
                    return Json(new { ok = false, error = "最多 5 个附件。" });
                foreach (JToken token in attachments)
                {
                    int itemId = token.Value<int?>("itemId") ?? 0;
                    int count = token.Value<int?>("count") ?? 0;
                    if (itemId <= 0 || count <= 0 || count > 999_999_999)
                        return Json(new { ok = false, error = "附件道具或数量无效。" });
                    if (!ItemsById.Value.ContainsKey(itemId) || !Inventory.IsValidClientItemId(itemId))
                        return Json(new { ok = false, error = $"附件道具 {itemId} 无效。" });
                    goods.Add(new PlayerMailRewardGoods
                    {
                        RewardType = (int)RewardType.Item,
                        TemplateId = (uint)itemId,
                        Count = count,
                        Id = 0,
                    });
                }
            }
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string mailId = $"gm-{Guid.NewGuid():N}";
            PlayerMail mail = new()
            {
                Id = mailId,
                GroupId = 0,
                Type = 0,
                Status = 0,
                SendName = sender,
                Title = title,
                Content = content,
                CreateTime = now,
                SendTime = now,
                ExpireTime = 0,
                RewardGoodsList = goods.Count > 0 ? goods : null,
                RewardClaimKey = $"mail:{mailId}",
                IsForbidDelete = false,
                IsSurvey = false,
                ReserveTime = 0,
            };
            using PlayerWorkspace workspace = PlayerWorkspace.Open(uid);
            bool ran = workspace.RunLocked(() =>
            {
                workspace.Session.player.Mails.Add(mail);
                workspace.Session.player.SaveChecked();
                NotifyMails notify = new()
                {
                    NewMailList =
                    [
                        new NotifyMails.NotifyMailsNewMailList
                        {
                            Id = mail.Id,
                            GroupId = mail.GroupId,
                            BatchId = mail.BatchId,
                            Type = mail.Type,
                            Status = mail.Status,
                            SendName = mail.SendName,
                            Title = mail.Title,
                            Content = mail.Content,
                            CreateTime = mail.CreateTime,
                            SendTime = mail.SendTime,
                            ExpireTime = mail.ExpireTime,
                            RewardGoodsList = mail.RewardGoodsList?.Select(entry => new MailRewardGoods
                            {
                                RewardType = entry.RewardType,
                                TemplateId = entry.TemplateId,
                                Count = entry.Count,
                                Level = entry.Level,
                                Quality = entry.Quality,
                                Grade = entry.Grade,
                                Breakthrough = entry.Breakthrough,
                                ConvertFrom = entry.ConvertFrom,
                                IsGift = entry.IsGift,
                                RewardMulti = entry.RewardMulti,
                                Id = entry.Id,
                            }).ToList(),
                            IsForbidDelete = mail.IsForbidDelete,
                            IsSurvey = mail.IsSurvey,
                            ReserveTime = mail.ReserveTime,
                        },
                    ],
                };
                workspace.Session.SendPush(notify);
            });
            if (!ran)
                return Json(new { ok = false, error = "Player session is busy." });
            Audit(ctx, "mail", uid, $"{title} attachments={goods.Count}");
            return Json(new { ok = true, message = $"已发送邮件 {title}（{goods.Count} 个附件）", mailId });
        }

        private static async Task<IResult> UpdatePlayerRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            if (uid <= 0)
                return Json(new { ok = false, error = "uid 必填。" });
            string? name = body["name"] is JValue nameValue && nameValue.Type == JTokenType.String ? nameValue.Value<string>() : null;
            string? sign = body["sign"] is JValue signValue && signValue.Type == JTokenType.String ? signValue.Value<string>() : null;
            int? level = body.Value<int?>("level");
            if (name is not null && (name.Trim().Length is < 1 or > 20 || name.Any(char.IsControl)))
                return Json(new { ok = false, error = "称呼长度需为 1-20 个字符且不能含控制字符。" });
            if (sign is not null && (sign.Length > 60 || sign.Any(char.IsControl)))
                return Json(new { ok = false, error = "签名最长 60 个字符且不能含控制字符。" });
            if (level is not null && !TableReaderV2.Parse<PlayerTable>().Any(row => row.Level == level.Value))
                return Json(new { ok = false, error = $"等级 {level} 不在玩家等级表内。" });
            using PlayerWorkspace workspace = PlayerWorkspace.Open(uid);
            List<string> changes = [];
            bool ran = workspace.RunLocked(() =>
            {
                PlayerData data = workspace.Session.player.PlayerData;
                if (name is not null && data.Name != name.Trim())
                {
                    changes.Add($"name: {data.Name} -> {name.Trim()}");
                    data.Name = name.Trim();
                }
                if (sign is not null && data.Sign != sign)
                {
                    changes.Add("sign 已更新");
                    data.Sign = sign;
                }
                if (level is not null && data.Level != level.Value)
                {
                    changes.Add($"level: {data.Level} -> {level.Value}");
                    data.Level = level.Value;
                    workspace.Session.SendPush(new NotifyPlayerLevel { Level = level.Value });
                }
                workspace.Session.player.SaveChecked();
            });
            if (!ran)
                return Json(new { ok = false, error = "Player session is busy." });
            if (changes.Count == 0)
                return Json(new { ok = true, message = "没有字段发生变化。" });
            Audit(ctx, "player-update", uid, string.Join("; ", changes));
            return Json(new { ok = true, message = string.Join("; ", changes) + "（名称/签名重登后显示）" });
        }

        // ---- sessions, logs, audit, backups ----

        private static IResult Sessions() => Json(new { ok = true, sessions = OnlineSessions() });

        private static async Task<IResult> KickRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            Session? session = uid > 0 ? Server.Instance.SessionFromUID(uid) : null;
            if (session is null || !session.IsAuthenticated)
                return Json(new { ok = false, error = "玩家不在线。" });
            _ = Task.Run(() =>
            {
                try
                {
                    session.SendPush(new ForceLogoutNotify { Code = 1030 });
                    session.DisconnectProtocol();
                }
                catch
                {
                }
            });
            Audit(ctx, "kick", uid, "ForceLogoutNotify 1030");
            return Json(new { ok = true, message = $"已踢下线 UID {uid}" });
        }

        private static IResult AuditList(int limit)
        {
            limit = Math.Clamp(limit, 1, 500);
            var docs = AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_audit")
                .Find(FilterDefinition<BsonDocument>.Empty)
                .SortByDescending(doc => doc["time"])
                .Limit(limit)
                .ToList();
            return Json(new { ok = true, entries = docs.Select(BsonToJson).ToList() });
        }

        private static IResult ReadLog(string file, int lines)
        {
            lines = Math.Clamp(lines, 10, 1000);
            string cwd = Directory.GetCurrentDirectory();
            string baseDir = AppContext.BaseDirectory;
            string key = file.Trim().ToLowerInvariant();
            string[] candidates = key switch
            {
                "mongod" => [Path.Combine(cwd, "..", ".runtime", "mongod.log"), Path.Combine(cwd, "logs", "mongod.log"), Path.Combine(baseDir, "logs", "mongod.log")],
                "server-err" or "error" => [Path.Combine(cwd, "..", ".runtime", "server.err.log"), Path.Combine(cwd, "logs", "server.err.log"), Path.Combine(baseDir, "logs", "server.err.log")],
                _ => [Path.Combine(cwd, "..", ".runtime", "server.out.log"), Path.Combine(cwd, "logs", "server.log"), Path.Combine(cwd, "server.log"), Path.Combine(baseDir, "logs", "server.log")],
            };
            string? path = candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
            if (path is null)
                return Json(new { ok = false, error = "未找到日志文件。", lines = Array.Empty<string>() });
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, stream.Length - 256 * 1024);
            stream.Seek(start, SeekOrigin.Begin);
            using StreamReader reader = new(stream, Encoding.UTF8);
            string text = reader.ReadToEnd();
            string[] all = text.Replace("\r\n", "\n").Split('\n');
            if (start > 0 && all.Length > 0)
                all = all.Skip(1).ToArray();
            string[] tail = all.Length > lines ? all[^lines..] : all;
            return Json(new { ok = true, file = Path.GetFileName(path), lines = tail });
        }

        private static readonly string[] BackupCollections = ["accounts", "players", "characters", "inventory", "stages"];

        private static IResult ListBackups(string uidText)
        {
            FilterDefinition<BsonDocument> filter = FilterDefinition<BsonDocument>.Empty;
            if (long.TryParse(uidText, out long uid) && uid > 0)
                filter = Builders<BsonDocument>.Filter.Eq("uid", uid);
            var docs = AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_backups")
                .Find(filter).Project(Builders<BsonDocument>.Projection.Include("uid").Include("time").Include("note"))
                .SortByDescending(doc => doc["time"])
                .Limit(100)
                .ToList();
            var rows = docs.Select(doc => new
            {
                id = doc["_id"].ToString(),
                uid = doc.GetValue("uid", 0).ToInt64(),
                time = doc.GetValue("time", 0).ToInt64(),
                note = doc.GetValue("note", string.Empty).AsString,
            }).ToList();
            return Json(new { ok = true, backups = rows });
        }

        private static BsonDocument? FindPlayerRaw(long uid) =>
            AscNet.Common.Common.db.GetCollection<BsonDocument>("players")
                .Find(Builders<BsonDocument>.Filter.Eq("player_data._id", uid)).FirstOrDefault();

        private static BsonDocument? FindUidRaw(string collection, long uid) =>
            AscNet.Common.Common.db.GetCollection<BsonDocument>(collection)
                .Find(Builders<BsonDocument>.Filter.Eq("uid", uid)).FirstOrDefault();

        private static async Task<IResult> CreateBackupRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            long uid = body.Value<long?>("uid") ?? 0;
            string note = (body.Value<string>("note") ?? string.Empty).Trim();
            if (uid <= 0)
                return Json(new { ok = false, error = "uid 必填。" });
            if (note.Length > 120)
                note = note[..120];
            BsonDocument docs = new()
            {
                ["players"] = FindPlayerRaw(uid) ?? (BsonValue)BsonNull.Value,
                ["characters"] = FindUidRaw("characters", uid) ?? (BsonValue)BsonNull.Value,
                ["inventory"] = FindUidRaw("inventory", uid) ?? (BsonValue)BsonNull.Value,
                ["stages"] = FindUidRaw("stages", uid) ?? (BsonValue)BsonNull.Value,
                ["accounts"] = AscNet.Common.Common.db.GetCollection<BsonDocument>("accounts")
                    .Find(Builders<BsonDocument>.Filter.Eq("uid", uid)).FirstOrDefault() ?? (BsonValue)BsonNull.Value,
            };
            if (docs["players"].IsBsonNull)
                return Json(new { ok = false, error = "玩家存档不存在。" });
            string id = Guid.NewGuid().ToString("N");
            AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_backups").InsertOne(new BsonDocument
            {
                ["_id"] = id,
                ["uid"] = uid,
                ["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["note"] = note,
                ["docs"] = docs,
            });
            Audit(ctx, "backup", uid, id);
            return Json(new { ok = true, message = "已创建玩家备份。", id });
        }

        private static async Task<IResult> RestoreBackupRequest(HttpContext ctx)
        {
            JObject? body = await ReadJson(ctx);
            if (body is null)
                return Json(new { ok = false, error = "Invalid JSON body." }, StatusCodes.Status400BadRequest);
            string id = (body.Value<string>("id") ?? string.Empty).Trim();
            if (id.Length == 0)
                return Json(new { ok = false, error = "备份 id 必填。" });
            BsonDocument? backup = AscNet.Common.Common.db.GetCollection<BsonDocument>("gm_backups")
                .Find(Builders<BsonDocument>.Filter.Eq("_id", id)).FirstOrDefault();
            if (backup is null || !backup.TryGetValue("docs", out BsonValue docsValue) || docsValue is not BsonDocument docs)
                return Json(new { ok = false, error = "备份不存在。" });
            long uid = backup.GetValue("uid", 0).ToInt64();
            if (Server.Instance.SessionFromUID(uid) is not null)
                return Json(new { ok = false, error = "请先让玩家下线再恢复备份。" });
            List<string> restored = [];
            foreach (string collection in BackupCollections)
            {
                if (!docs.TryGetValue(collection, out BsonValue value) || value is not BsonDocument doc)
                    continue;
                BsonValue documentId = doc["_id"];
                AscNet.Common.Common.db.GetCollection<BsonDocument>(collection)
                    .ReplaceOne(Builders<BsonDocument>.Filter.Eq("_id", documentId), doc, new ReplaceOptions { IsUpsert = true });
                restored.Add(collection);
            }
            Audit(ctx, "backup-restore", uid, id);
            return Json(new { ok = true, message = $"已恢复备份（{string.Join(", ", restored)}）。" });
        }
    }
}
