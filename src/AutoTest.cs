using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace LayerGuard
{
    /// <summary>
    /// 自动驾驶测试（Update 状态机版）：
    /// 开局 → 连续过层 → 记录 Safe Landing 每层数据 → 写报告 → 退出。
    /// 由配置 Testing/AutoTest 打开。
    /// </summary>
    internal static class AutoTest
    {
        private enum Phase { Idle, WaitMenu, Starting, WaitWorld, Collecting, RequestLayer, WaitLayer, Done }

        private const int MaxLayers = 9;

        internal static bool Running;
        private static Phase _phase = Phase.Idle;
        private static float _phaseDeadline;
        private static int _layerIndex;
        private static int _startDepth;
        private static int _frame;
        private static readonly List<string> _report = new List<string>();
        private static string _heartbeatPath;

        internal static void Start()
        {
            if (Running) return;
            Running = true;
            _phase = Phase.WaitMenu;
            _frame = 0;
            _report.Clear();
            _report.Add("Safe Landing 自动测试报告");
            _report.Add("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            _report.Add("");
            Heartbeat("启动状态机");
            Stage("开始，等待预开局界面");
        }

        internal static void Tick()
        {
            if (!Running) return;
            _frame++;
            if (_frame % 120 == 0) Heartbeat($"phase={_phase} frame={_frame} scene={SceneName()}");

            try
            {
                switch (_phase)
                {
                    case Phase.WaitMenu: TickWaitMenu(); break;
                    case Phase.WaitWorld: TickStarting(); break;
                    case Phase.Collecting: TickCollecting(); break;
                    case Phase.RequestLayer: TickRequestLayer(); break;
                    case Phase.WaitLayer: TickWaitLayer(); break;
                }
            }
            catch (Exception e)
            {
                Finish("状态机异常：" + e);
            }
        }

        private static void TickWaitMenu()
        {
            var pre = FindPreRun();
            if (pre == null) return;

            Stage("找到预开局界面（激活=" + pre.gameObject.activeInHierarchy + "，场景=" + SceneName() + "）");
            _report.Add("[信息] 场景=" + SceneName() + "，PreRunScript 激活=" + pre.gameObject.activeInHierarchy);

            try
            {
                PlayerPrefs.SetInt("didbasiccourse", 1);
                PlayerPrefs.SetInt("didIntro", 1);
                var warn = pre.contentWarning;
                if (warn != null && warn.activeSelf) warn.SetActive(false);

                // 有存档就继续，没有就开新局
                if (SaveSystem.HasSave()) pre.LoadRun();
                else pre.StartRun();
                _report.Add("[信息] 已触发" + (SaveSystem.HasSave() ? "读档" : "新开局"));
            }
            catch (Exception e)
            {
                Finish("开局失败：" + e);
                return;
            }

            _phase = Phase.WaitWorld;
            _phaseDeadline = Time.realtimeSinceStartup + 120f;
        }

        private static void TickStarting()
        {
            if (WorldOk())
            {
                Stage("世界已生成");
                _phase = Phase.Collecting;
                _phaseDeadline = Time.realtimeSinceStartup + 4f;
                return;
            }
            if (Time.realtimeSinceStartup > _phaseDeadline) Finish("等世界生成超时");
        }

        private static void TickCollecting()
        {
            if (Time.realtimeSinceStartup < _phaseDeadline) return;
            CollectLayer(_layerIndex);
            _layerIndex = 1;
            _phase = Phase.RequestLayer;
        }

        private static void TickRequestLayer()
        {
            var w = WorldGeneration.world;
            if (w == null) { Finish("world 为空，无法换层"); return; }

            _startDepth = (int)w.biomeDepth;
            if (_startDepth >= 10) { Finish(null); return; }

            Stage($"请求换层（当前 depth={_startDepth}）");
            try { w.StartCoroutine(w.RegenerateWorld()); }
            catch (Exception e) { Finish("RegenerateWorld 失败：" + e.Message); return; }

            _phase = Phase.WaitLayer;
            _phaseDeadline = Time.realtimeSinceStartup + 180f;
        }

        private static void TickWaitLayer()
        {
            var w = WorldGeneration.world;
            if (w == null) { Finish("换层后 world 为空"); return; }

            if (!w.generatingWorld && (int)w.biomeDepth != _startDepth)
            {
                Stage($"已到新层 depth={w.biomeDepth}，等待实体生成");
                _phase = Phase.Collecting;
                _phaseDeadline = Time.realtimeSinceStartup + 4f;
                return;
            }
            if (Time.realtimeSinceStartup > _phaseDeadline) Finish("换层超时");
        }

        private static PreRunScript FindPreRun()
        {
            var pre = PreRunScript.instance;
            if (pre != null) return pre;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<PreRunScript>();
                if (all != null && all.Length > 0) return all[0];
            }
            catch { }
            try { return UnityEngine.Object.FindObjectOfType<PreRunScript>(); } catch { }
            return null;
        }

        private static bool WorldOk()
        {
            var w = WorldGeneration.world;
            return w != null && !w.generatingWorld;
        }

        private static string SceneName()
        {
            try { return UnityEngine.SceneManagement.SceneManager.GetActiveScene().name; } catch { return "?"; }
        }

        private static void Stage(string text)
        {
            _report.Add("[阶段] " + text);
            try { Plugin.Log.LogInfo("AutoTest 阶段：" + text); } catch { }
        }

        private static void Heartbeat(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(_heartbeatPath))
                {
                    string baseDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? ".";
                    _heartbeatPath = Path.GetFullPath(Path.Combine(baseDir, "..", "SafeLandingHeartbeat.txt"));
                    File.WriteAllText(_heartbeatPath, "");
                }
                File.AppendAllText(_heartbeatPath, DateTime.Now.ToString("HH:mm:ss") + " " + text + "\n");
            }
            catch { }
        }

        private static void CollectLayer(int index)
        {
            var w = WorldGeneration.world;
            _report.Add($"===== 第 {index} 层（biomeDepth={(w != null ? w.biomeDepth.ToString() : "?")}）=====");
            if (LayerGuardCore.LastReport.Count == 0) _report.Add("（没有 Safe Landing 记录）");
            else _report.AddRange(LayerGuardCore.LastReport);
            _report.Add("");
            LayerGuardCore.LastReport.Clear();

            if (_layerIndex >= MaxLayers) { Finish(null); return; }
        }

        private static void Finish(string fail)
        {
            if (!Running) return;
            Running = false;
            _phase = Phase.Done;

            if (fail != null)
            {
                _report.Add("!! 测试中止：" + fail);
                try { Plugin.Log.LogError("AutoTest 中止：" + fail); } catch { }
            }
            else _report.Add("== 测试完成 ==");

            try
            {
                string baseDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? ".";
                string path = Path.GetFullPath(Path.Combine(baseDir, "..", "SafeLandingTestReport.txt"));
                File.WriteAllText(path, string.Join("\n", _report), new System.Text.UTF8Encoding(false));
                Plugin.Log.LogInfo("报告已写入：" + path);
            }
            catch (Exception e)
            {
                try { Plugin.Log.LogError("写报告失败：" + e); } catch { }
            }

            try { Application.Quit(); } catch { }
        }
    }
}
