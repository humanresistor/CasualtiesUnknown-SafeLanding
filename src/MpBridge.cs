using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LayerGuard
{
    /// <summary>
    /// 联机桥：接管 Together 的落点函数 Util.PlaceBody_FindSpawnLocation(float x, Body b)。
    /// 做法是 postfix —— 先让 Together 自己算出落点，我们再校验/修正，
    /// 所以即使 Together 改版、我们拿不到它的内部状态，也不会崩。
    /// </summary>
    internal static class MpBridge
    {
        private static bool _installed;
        private static readonly Dictionary<int, List<Vector2>> AssignedByDepth = new Dictionary<int, List<Vector2>>();

        internal static void TryInstall(Harmony harmony)
        {
            try
            {
                Type util = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { util = asm.GetType("CasualtiesTogetherUtils.Util", false); } catch { }
                    if (util != null) break;
                }
                if (util == null) return;

                var method = util.GetMethod("PlaceBody_FindSpawnLocation",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new[] { typeof(float), typeof(Body) }, null);
                if (method == null) return;

                var postfix = new HarmonyMethod(typeof(MpBridge).GetMethod(nameof(Postfix),
                    BindingFlags.NonPublic | BindingFlags.Static));
                harmony.Patch(method, postfix: postfix);
                _installed = true;
                Plugin.Log.LogInfo("Safe Landing: 已接管联机落点函数 Together.Util.PlaceBody_FindSpawnLocation");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Safe Landing: 接管联机落点失败（联机功能不可用）: " + e.Message);
            }
        }

        private static void Postfix(float x, Body b, ref Vector2 __result)
        {
            try
            {
                if (!_installed || !Plugin.CfgEnabled.Value) return;
                if (!Plugin.InMultiplayerSession()) return;
                if (!Plugin.NetIsServer()) return;

                var w = WorldGeneration.world;
                if (w == null || b == null) return;

                int depth = (int)w.biomeDepth;
                bool fallback = Mathf.Abs(__result.y - (w.height - 3)) < 0.2f;

                if (Plugin.CfgVerbose.Value)
                    if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo($"[MP] 落点请求 x={x:0.0} 玩家={b.transform.name} Together给出=({__result.x:0.0},{__result.y:0.0}) 兜底分支={fallback} depth={depth}");

                // 第 0/10/11 层不动（地表/上升层/结局）
                if (depth == 0 || depth >= 10) return;

                Vector2 adjusted;
                if (!TryFindSafeSpot(w, __result, out adjusted))
                {
                    if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo("[MP] 没找到更安全的点，保留 Together 的落点");
                    return;
                }

                // 与已经分配过的玩家错开
                adjusted = Separate(depth, adjusted);

                if (Vector2.Distance(adjusted, __result) > 0.05f)
                {
                    if (Plugin.CfgVerbose.Value) Plugin.Log.LogInfo($"[MP] 落点调整 ({__result.x:0.0},{__result.y:0.0}) → ({adjusted.x:0.0},{adjusted.y:0.0})");
                }
                __result = adjusted;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Safe Landing MP postfix: " + e.Message);
            }
        }

        private static bool TryFindSafeSpot(WorldGeneration w, Vector2 desired, out Vector2 spot)
        {
            spot = desired;
            int box = Mathf.Max(8, Plugin.CfgSearchBox.Value);
            int step = Mathf.Max(1, Plugin.CfgColumnStep.Value);
            int minCells = Mathf.Max(1, Plugin.CfgMinOpenCells.Value);
            int maxDy = Mathf.Max(1, Plugin.CfgMaxVerticalShift.Value);

            var threats = LayerGuardCore.CollectThreats();
            Vector2Int startBlock = w.WorldToBlockPos(desired);

            for (int off = 0; off <= box; off += step)
            {
                foreach (int o in off == 0 ? new[] { 0 } : new[] { off, -off })
                {
                    int bx = startBlock.x + o;
                    if (bx < 1 || bx > (int)w.width - 2) continue;
                    if (!LayerGuardCore.TryFindLanding(w, bx, out Vector2Int landing)) continue;

                    Vector2 candidate = w.BlockToWorldPos(landing);
                    if (Mathf.Abs(candidate.y - desired.y) > maxDy) continue;

                    int cells = LayerGuardCore.AirVolume(landing, box, 4000, out bool touched);
                    if (!(touched || cells >= minCells)) continue;

                    var hit = Physics2D.Raycast(candidate + Vector2.up * 0.5f, Vector2.down, 1.6f, LayerMask.GetMask("Ground"));
                    if (hit.collider == null) continue;

                    bool threatFree = true;
                    foreach (var t in threats)
                    {
                        float dist = Vector2.Distance(candidate, t.pos);
                        if (dist > t.range) continue;
                        if (Plugin.CfgUseLineOfSight.Value)
                        {
                            var los = Physics2D.Linecast(candidate, t.pos, LayerMask.GetMask("Ground"));
                            if (los.collider != null) continue;
                        }
                        threatFree = false;
                        break;
                    }
                    if (!threatFree) continue;

                    spot = candidate;
                    return true;
                }
            }
            return false;
        }

        private static Vector2 Separate(int depth, Vector2 candidate)
        {
            if (!AssignedByDepth.TryGetValue(depth, out var list))
            {
                list = new List<Vector2>();
                AssignedByDepth[depth] = list;
            }

            float minSep = Mathf.Max(1, Plugin.CfgMinSeparation.Value);
            Vector2 result = candidate;

            for (int attempt = 0; attempt < 6; attempt++)
            {
                bool clash = false;
                foreach (var p in list)
                {
                    if (Mathf.Abs(result.x - p.x) < minSep && Mathf.Abs(result.y - p.y) < 2f) { clash = true; break; }
                }
                if (!clash) break;
                result.x += minSep;
            }

            list.Add(result);
            return result;
        }

        internal static void ResetDepthCache()
        {
            AssignedByDepth.Clear();
        }
    }
}
