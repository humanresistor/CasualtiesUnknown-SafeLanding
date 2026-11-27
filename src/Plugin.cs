using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace LayerGuard
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "humanresistor.cu.safelanding";
        public const string PluginName = "Safe Landing";
        public const string PluginVersion = "0.2.1";

        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> CfgEnabled;
        internal static ConfigEntry<bool> CfgVerbose;
        internal static ConfigEntry<bool> CfgSkipMultiplayer;
        internal static ConfigEntry<bool> CfgFallbackToLargest;
        internal static ConfigEntry<bool> CfgAutoTest;

        internal static ConfigEntry<int> CfgMinOpenCells;
        internal static ConfigEntry<int> CfgSearchBox;
        internal static ConfigEntry<int> CfgColumnStep;
        internal static ConfigEntry<int> CfgMaxVerticalShift;
        internal static ConfigEntry<int> CfgMinSeparation;

        internal static ConfigEntry<int> CfgMeleeRadius;
        internal static ConfigEntry<int> CfgMeleeMinShift;
        internal static ConfigEntry<int> CfgGeyserRadius;
        internal static ConfigEntry<int> CfgRadiationRadius;
        internal static ConfigEntry<int> CfgTurretRange;
        internal static ConfigEntry<int> CfgSoundCannonRange;
        internal static ConfigEntry<int> CfgLaserDroneRange;
        internal static ConfigEntry<int> CfgCeilingTurretRange;
        internal static ConfigEntry<bool> CfgUseLineOfSight;

        internal static bool MultiplayerLoaded;

        private static bool? _netIsServerCache;

        /// <summary>联机会话里当前进程是不是权威端（房主/专用服务器）。</summary>
        internal static bool NetIsServer()
        {
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = asm.GetType("Together.Net", false); } catch { }
                    if (t == null) continue;
                    var p = t.GetProperty("IsServer", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (p != null && p.PropertyType == typeof(bool)) return (bool)p.GetValue(null);
                }
            }
            catch { }
            return true;
        }

        /// <summary>只有真正处于联机会话时才返回 true（装了联机 mod 但单机玩不受影响）。</summary>
        internal static bool InMultiplayerSession()
        {
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type netType = null;
                    try { netType = asm.GetType("Together.Net", false); } catch { }
                    if (netType == null) continue;
                    var prop = netType.GetProperty("IsRunning", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (prop != null && prop.PropertyType == typeof(bool))
                        return (bool)prop.GetValue(null);
                }
            }
            catch { }
            return false;
        }

        private void Awake()
        {
            Log = Logger;

            CfgEnabled = Config.Bind("General", "Enabled", true, "总开关 / Master switch");
            CfgVerbose = Config.Bind("General", "VerboseLog", false, "每个候选点的连通格数、威胁都打印到日志 / Log every candidate");
            CfgSkipMultiplayer = Config.Bind("General", "SkipWhenMultiplayer", true, "检测到联机 mod 时整体跳过（联机落点由房主决定）/ Skip entirely when the multiplayer mod is loaded");
            CfgFallbackToLargest = Config.Bind("General", "FallbackToLargest", true, "所有候选都不合格时选连通最大的那个 / Use the largest space when nothing qualifies");
            CfgAutoTest = Config.Bind("Testing", "AutoTest", false, "自动开局并连续过 9 层，记录落点数据后退出（测试用，会禁用成就）/ Auto-start a run, walk 9 layers, dump a report and quit");

            CfgMinOpenCells = Config.Bind("Space", "MinOpenCells", 400, "连通空气格数达到它就认为空间够大 / Air cells required to consider the cave big enough");
            CfgSearchBox = Config.Bind("Space", "SearchBox", 64, "flood fill 与换列搜索的最大半径（格）/ Max radius in blocks for flood fill and column search");
            CfgColumnStep = Config.Bind("Space", "ColumnStep", 4, "换列步长（格）/ Column step in blocks");
            CfgMinSeparation = Config.Bind("Multiplayer", "MinSeparation", 3, "联机时玩家之间的最小水平间距（格）/ Minimum horizontal separation between players in multiplayer");
            CfgMaxVerticalShift = Config.Bind("Space", "MaxVerticalShift", 8, "允许的落点垂直位移上限（格）。超过就放弃该列，防止被瞬移到上层/下层洞穴 / Max allowed vertical difference for a candidate, in blocks");

            CfgMeleeRadius = Config.Bind("Threats", "MeleeTrapRadius", 5, "近战陷阱处理半径（格）/ Radius that triggers melee trap relocation");
            CfgMeleeMinShift = Config.Bind("Threats", "MeleeMinShift", 4, "近战陷阱最少挪开多少格（不足时按碰撞体自动加长）/ Minimum shift for melee traps");
            CfgGeyserRadius = Config.Bind("Threats", "GeyserRadius", 8, "喷泉视为危险的距离（格，液体会流动）/ Distance at which a geyser disqualifies a spot");
            CfgRadiationRadius = Config.Bind("Threats", "RadiationRadius", 12, "辐射源视为危险的距离（格）/ Distance at which a radiation source disqualifies a spot");
            CfgTurretRange = Config.Bind("Threats", "TurretRange", 100, "炮塔射程（格）/ Turret range in blocks");
            CfgSoundCannonRange = Config.Bind("Threats", "SoundCannonRange", 50, "音波炮射程（格）/ Sound cannon range in blocks");
            CfgLaserDroneRange = Config.Bind("Threats", "LaserDroneRange", 64, "激光无人机射程（格）/ Laser drone range in blocks");
            CfgCeilingTurretRange = Config.Bind("Threats", "CeilingTurretRange", 60, "天花板炮塔的有效距离（格，原版无距离限制）/ Effective ceiling turret range in blocks");
            CfgUseLineOfSight = Config.Bind("Threats", "UseLineOfSight", true, "远程陷阱被地形挡住时不算威胁 / Ignore ranged traps that are blocked by terrain");

            MultiplayerLoaded = AppDomain.CurrentDomain.GetAssemblies()
                .Any(a => { try { return a.GetName().Name.IndexOf("Together", StringComparison.OrdinalIgnoreCase) >= 0; } catch { return false; } });

            if (MultiplayerLoaded)
                Log.LogInfo("检测到联机 mod（仅当真正进入联机会话时才会让位给房主的落点逻辑）");

            var harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(PlaceBodyPatch));
            MpBridge.TryInstall(harmony);
            Log.LogInfo($"Safe Landing {PluginVersion} loaded");

            if (CfgAutoTest.Value)
            {
                Log.LogWarning("AutoTest 已开启：自动开局 → 连续过层 → 写报告 → 退出");
                Application.runInBackground = true;
                LayerGuardRunner.Ensure(gameObject);
                AutoTest.Start();
            }
        }
    }

    [HarmonyPatch(typeof(Body), nameof(Body.PlaceBody))]
    internal static class PlaceBodyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Body __instance)
        {
            try
            {
                if (!Plugin.CfgEnabled.Value) return;
                if (Plugin.InMultiplayerSession())
                {
                    if (!Plugin.NetIsServer())
                    {
                        if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo("Safe Landing: 联机客户端，落点交给房主，本端不干预");
                        return;
                    }
                    if (Plugin.CfgSkipMultiplayer.Value)
                        if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo("Safe Landing: 联机权威端，按房主视角计算安全落点");
                }
                if (__instance == null) return;
                if (PlayerCamera.main == null || PlayerCamera.main.body != __instance) return;
                if (WorldGeneration.world == null) return;

                var runner = LayerGuardRunner.Ensure(__instance.gameObject);
                if (runner != null) runner.StartCoroutine(LayerGuardCore.Run(__instance));
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("PlaceBody postfix failed: " + e);
            }
        }
    }

    internal class LayerGuardRunner : MonoBehaviour
    {
        private static LayerGuardRunner _instance;

        private void Update()
        {
            try { AutoTest.Tick(); } catch (Exception e) { Plugin.Log.LogError("AutoTest tick failed: " + e); }
        }

        internal static LayerGuardRunner Ensure(GameObject host = null)
        {
            if (_instance != null) return _instance;
            if (host != null)
            {
                _instance = host.AddComponent<LayerGuardRunner>();
                return _instance;
            }
            var go = new GameObject("LayerGuardRunner");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<LayerGuardRunner>();
            return _instance;
        }
    }

    internal static class LayerGuardCore
    {
        internal class Threat
        {
            public string kind;
            public Vector2 pos;
            public float range;
        }

        private class Candidate
        {
            public int offset;
            public int blockX;
            public Vector2Int landing;
            public Vector2 world;
            public int cells;
            public bool touchedEdge;
            public bool spaceOk;
            public bool threatFree = true;
            public List<string> threats = new List<string>();
        }

        internal static IEnumerator Run(Body body)
        {
            // 等地形与实体（陷阱）都生成完：WorldPlaceEntities 在 WorldPlacePlayer 之后
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                var w = WorldGeneration.world;
                if (w == null) yield break;
                if (!w.generatingWorld) break;
            }
            yield return null;

            try
            {
                Execute(body);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Safe Landing failed: " + e);
            }
        }

        internal static readonly List<string> LastReport = new List<string>();

        private static void Report(string line)
        {
            LastReport.Add(line);
            if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo(line);
        }

        private static void Execute(Body body)
        {
            var w = WorldGeneration.world;
            if (w == null || body == null) return;

            int depth = (int)w.biomeDepth;
            if (depth == 0 || depth >= 10)
            {
                if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo($"Safe Landing: 第 {depth} 层（地表/上升层/结局）不干预落点");
                return;
            }

            Vector2 original = body.transform.position;
            Vector2Int startBlock = w.WorldToBlockPos(original);

            LastReport.Clear();
            var threats = CollectThreats();
            var candidates = new List<Candidate>();
            int box = Mathf.Max(8, Plugin.CfgSearchBox.Value);
            int step = Mathf.Max(1, Plugin.CfgColumnStep.Value);
            int minCells = Mathf.Max(1, Plugin.CfgMinOpenCells.Value);
            int maxOffset = box;

            for (int off = 0; off <= maxOffset; off += step)
            {
                var offsets = off == 0 ? new[] { 0 } : new[] { off, -off };
                foreach (int o in offsets)
                {
                    var c = EvaluateColumn(w, startBlock.x + o, o, box, minCells, threats, original);
                    if (c != null) candidates.Add(c);
                }
            }

            if (candidates.Count == 0)
            {
                if (Plugin.CfgVerbose.Value) Plugin.Log.LogWarning("Safe Landing: 没有找到任何候选落点，保持原版位置");
                return;
            }

            Candidate chosen = candidates
                .Where(c => c.spaceOk && c.threatFree)
                .OrderBy(c => Mathf.Abs(c.offset))
                .FirstOrDefault();

            if (chosen == null)
            {
                if (Plugin.CfgFallbackToLargest.Value)
                {
                    chosen = candidates
                        .OrderByDescending(c => c.cells)
                        .ThenBy(c => Mathf.Abs(c.offset))
                        .First();
                    LastReport.Add("!! 无安全候选，回退最大空间");
                    if (Plugin.CfgVerbose.Value) Plugin.Log.LogWarning($"Safe Landing: 无安全候选，回退到最大空间 列{chosen.blockX}（{chosen.cells} 格）" +
                                          (chosen.threats.Count > 0 ? " 威胁：" + string.Join("、", chosen.threats) : ""));
                }
                else
                {
                    if (Plugin.CfgVerbose.Value) Plugin.Log.LogWarning("Safe Landing: 无安全候选且 FallbackToLargest 关闭，保持原版位置");
                    return;
                }
            }

            if (Plugin.CfgVerbose.Value)
            {
                foreach (var c in candidates)
                {
                    Report($"[候选] 列{c.blockX} 偏移{c.offset:+0;-0;0} 连通{c.cells}格 触边={c.touchedEdge} 空间={(c.spaceOk ? "OK" : "小")} 威胁={(c.threatFree ? "无" : string.Join("、", c.threats))}");
                }
            }

            Vector2 delta = chosen.world - original;
            if (Mathf.Abs(delta.x) > 0.01f || Mathf.Abs(delta.y) > 0.01f)
            {
                Relocate(body, chosen.world);
                Report($"落点 列{startBlock.x} → 列{chosen.blockX}（x{delta.x:+0.0;-0.0;0}, y{delta.y:+0.0;-0.0;0}） 候选数={candidates.Count}");
            }
            else
            {
                Report($"落点未移动（列{chosen.blockX}, 连通{chosen.cells}格） 候选数={candidates.Count}");
            }

            MoveMeleeTraps(chosen.world);
        }

        private static Candidate EvaluateColumn(WorldGeneration w, int blockX, int offset, int box, int minCells, List<Threat> threats, Vector2 originalWorld)
        {
            if (blockX < 1 || blockX > (int)w.width - 2) return null;
            if (!TryFindLanding(w, blockX, out Vector2Int landing)) return null;

            Vector2 landingWorld = w.BlockToWorldPos(landing);

            // 垂直位移太大 = 其实是跳到了别的洞穴/别的层，直接放弃
            float dy = Mathf.Abs(landingWorld.y - originalWorld.y);
            if (dy > Mathf.Max(1, Plugin.CfgMaxVerticalShift.Value)) return null;

            // 脚下必须是实体，头顶要留空，避免悬空掉落
            var groundHit = Physics2D.Raycast(landingWorld + Vector2.up * 0.5f, Vector2.down, 1.6f, LayerMask.GetMask("Ground"));
            if (groundHit.collider == null) return null;
            if (w.GetBlock(new Vector2Int(landing.x, landing.y + 1)) != 0) return null;

            var c = new Candidate
            {
                offset = offset,
                blockX = blockX,
                landing = landing,
                world = w.BlockToWorldPos(landing),
            };

            c.cells = AirVolume(landing, box, 4000, out bool touched);
            c.touchedEdge = touched;
            c.spaceOk = touched || c.cells >= minCells;

            foreach (var t in threats)
            {
                float dist = Vector2.Distance(c.world, t.pos);
                if (dist > t.range) continue;
                bool los = true;
                if (Plugin.CfgUseLineOfSight.Value)
                {
                    var hit = Physics2D.Linecast(c.world, t.pos, LayerMask.GetMask("Ground"));
                    los = hit.collider == null;
                }
                if (!los) continue;
                c.threatFree = false;
                c.threats.Add($"{t.kind}@距{dist:0}");
            }

            return c;
        }

        internal static bool TryFindLanding(WorldGeneration w, int bx, out Vector2Int landing)
        {
            landing = default;
            bool seenAir = false;
            for (int by = (int)w.height - 2; by >= 1; by--)
            {
                if (w.GetBlock(new Vector2Int(bx, by)) == 0)
                {
                    seenAir = true;
                }
                else if (seenAir)
                {
                    landing = new Vector2Int(bx, by + 1);
                    return true;
                }
            }
            return false;
        }

        internal static int AirVolume(Vector2Int start, int box, int cap, out bool touchedEdge)
        {
            touchedEdge = false;
            var w = WorldGeneration.world;
            int minX = Mathf.Max(1, start.x - box);
            int maxX = Mathf.Min((int)w.width - 2, start.x + box);
            int minY = Mathf.Max(1, start.y - box);
            int maxY = Mathf.Min((int)w.height - 2, start.y + box);

            var visited = new HashSet<long>();
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            visited.Add(((long)start.x << 32) ^ (uint)start.y);

            int count = 0;
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                count++;
                if (count >= cap)
                {
                    touchedEdge = true;
                    return cap;
                }
                if (p.x <= minX || p.x >= maxX || p.y <= minY || p.y >= maxY) touchedEdge = true;

                for (int d = 0; d < 4; d++)
                {
                    int nx = p.x + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    int ny = p.y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;
                    long key = ((long)nx << 32) ^ (uint)ny;
                    if (!visited.Add(key)) continue;
                    if (w.GetBlock(new Vector2Int(nx, ny)) != 0) continue;
                    queue.Enqueue(new Vector2Int(nx, ny));
                }
            }
            return count;
        }

        internal static List<Threat> CollectThreats()
        {
            var list = new List<Threat>();
            try
            {
                foreach (var t in UnityEngine.Object.FindObjectsOfType<TurretScript>())
                    list.Add(new Threat { kind = "炮塔", pos = t.transform.position, range = Plugin.CfgTurretRange.Value });
                foreach (var t in UnityEngine.Object.FindObjectsOfType<SoundCannon>())
                    list.Add(new Threat { kind = "音波炮", pos = t.transform.position, range = Plugin.CfgSoundCannonRange.Value });
                foreach (var t in UnityEngine.Object.FindObjectsOfType<LaserDroneScript>())
                    list.Add(new Threat { kind = "激光无人机", pos = t.transform.position, range = Plugin.CfgLaserDroneRange.Value });
                foreach (var t in UnityEngine.Object.FindObjectsOfType<CeilingTurret>())
                    list.Add(new Threat { kind = "天花板炮塔", pos = t.transform.position, range = Plugin.CfgCeilingTurretRange.Value });
                foreach (var t in UnityEngine.Object.FindObjectsOfType<GeyserScript>())
                    list.Add(new Threat { kind = "喷泉", pos = t.transform.position, range = Plugin.CfgGeyserRadius.Value });
                foreach (var t in UnityEngine.Object.FindObjectsOfType<RadioactiveObject>())
                    list.Add(new Threat { kind = "辐射源", pos = t.transform.position, range = Plugin.CfgRadiationRadius.Value });
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("CollectThreats failed: " + e);
            }
            return list;
        }

        private static void MoveMeleeTraps(Vector2 spawn)
        {
            float radius = Mathf.Max(1, Plugin.CfgMeleeRadius.Value);
            int moved = 0;

            try
            {
                moved += Shift<BearTrap>(spawn, radius);
                moved += Shift<SpikeStabberScript>(spawn, radius);
                moved += Shift<FanTrap>(spawn, radius);
                moved += Shift<MineScript>(spawn, radius);
                moved += Shift<GunmineScript>(spawn, radius);
                moved += Shift<SawbladeScript>(spawn, radius);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("MoveMeleeTraps failed: " + e);
            }

            if (moved > 0 && Plugin.CfgVerbose.Value) Plugin.Log.LogInfo($"Safe Landing: 挪开了 {moved} 个近战陷阱");
        }

        private static int Shift<T>(Vector2 spawn, float radius) where T : Component
        {
            int moved = 0;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<T>())
            {
                if (t == null) continue;
                Vector2 p = t.transform.position;
                if (Vector2.Distance(p, spawn) > radius) continue;

                float dir = Mathf.Sign(p.x - spawn.x);
                if (dir == 0f) dir = 1f;

                float shift = Mathf.Max(1, Plugin.CfgMeleeMinShift.Value);
                var col = t.GetComponent<Collider2D>();
                if (col != null) shift = Mathf.Max(shift, col.bounds.extents.x + 2f);

                Vector3 np = t.transform.position + new Vector3(dir * shift, 0f, 0f);
                var rb = t.GetComponent<Rigidbody2D>();
                if (rb != null) rb.position = np;
                t.transform.position = np;
                moved++;

                if (Plugin.CfgVerbose.Value)
                    Plugin.Log.LogInfo($"Safe Landing: 近战陷阱 {typeof(T).Name} 从 {p} 挪到 {np}（{shift:0.0} 格）");
            }
            return moved;
        }

        private static void Relocate(Body body, Vector2 pos)
        {
            body.transform.position = pos;
            if (PlayerCamera.main != null) PlayerCamera.main.transform.position = pos;
            var rb = body.GetComponent<Rigidbody2D>();
            if (rb != null) rb.position = pos;
        }
    }
}
