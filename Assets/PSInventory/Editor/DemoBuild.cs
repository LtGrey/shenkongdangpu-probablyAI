using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace PSInventory.EditorTools
{
    /// <summary>
    /// 打包 PC 试玩版（Windows x64）的一键入口。
    ///
    /// 为什么要有这个而不是每次点 File &gt; Build Settings：
    /// 那边的勾选状态是<b>存在 Editor 里的</b>，会忘 —— 上次开过 Development Build
    /// 或 Autoconnect Profiler 就一直是开的，打出来的包带着调试信息、体积翻倍，
    /// 而且"这次到底打没打进去 SampleScene"每次都得肉眼确认一遍。
    /// 这里把要发货的那套写死，跑一次就是一个干净的 Release 包。
    ///
    /// 输出：<c>Build/PC/深空当铺.exe</c>（Build 已在 .gitignore 里）。
    /// </summary>
    public static class DemoBuild
    {
        private const string FirstScene = "Assets/Scenes/StartMenu.unity";
        private const string OutputDir = "Build/PC";
        private const string ExeName = "深空当铺.exe";

        [MenuItem("Tools/深空当铺/打包 PC Demo（Windows x64）", false, 40)]
        public static void BuildPcDemo()
        {
            // ── 1. 场景表 ──
            // 只取打勾的：Build Settings 里留一条没勾的旧场景是常事，
            // 直接读 m_Scenes 会把它也塞进包里（而且它还会变成可加载的）。
            var scenes = new List<string>();
            EditorBuildSettingsScene[] all = EditorBuildSettings.scenes;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].enabled && !string.IsNullOrEmpty(all[i].path))
                    scenes.Add(all[i].path);
            }

            if (scenes.Count == 0)
            {
                EditorUtility.DisplayDialog("打包中止",
                    "Build Settings 里一个打勾的场景都没有，包出来是黑屏。\n" +
                    "先把 StartMenu / LevelSelect / HydroponicScene 勾上。", "好");
                return;
            }

            if (scenes[0] != FirstScene)
            {
                EditorUtility.DisplayDialog("打包中止",
                    "第一个场景应该是 " + FirstScene + "（现在排第一的是 " + scenes[0] + "）。\n" +
                    "启动场景就是下标 0 那个，排错了会直接进关卡。\n" +
                    "在 Build Settings 里把它拖到最上面。", "好");
                return;
            }

            // ── 2. 体检（只提示，不拦）──
            ReportSmells(scenes);

            // ── 3. 切平台 ──
            // SwitchActiveBuildTarget 会触发一次全量重导入，慢但只在这一步慢一次。
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                Debug.Log("[DemoBuild] 切到 StandaloneWindows64 …");
                if (!EditorUserBuildSettings.SwitchActiveBuildTarget(
                        BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
                {
                    EditorUtility.DisplayDialog("打包中止",
                        "切平台失败（可能有脚本正在编译）。等编译转完再点一次。", "好");
                    return;
                }
            }

            Directory.CreateDirectory(OutputDir);
            string exePath = Path.Combine(OutputDir, ExeName).Replace('\\', '/');

            // ── 4. 打包 ──
            // BuildOptions.None = Release、不带 Development Build、不自动连 Profiler。
            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = exePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result != BuildResult.Succeeded)
            {
                Debug.LogError("[DemoBuild] 打包失败：" + summary.result +
                               "，错误 " + summary.totalErrors + " 条。看 Console 里第一条红字。");
                return;
            }

            Debug.Log("[DemoBuild] 打包完成：" + exePath +
                      "，耗时 " + summary.totalTime.TotalSeconds.ToString("0.0") + " 秒，" +
                      "产物 " + (summary.totalSize / 1024f / 1024f).ToString("0.0") + " MB，" +
                      "场景 " + scenes.Count + " 个。");

            EditorUtility.RevealInFinder(exePath);
        }

        /// <summary>
        /// 出货前值得看一眼的几项。都是<b>提示</b>不是拦阻 —— 它们不影响包能不能跑，
        /// 只影响"别人拿到手的第一印象"，所以不替你决定。
        /// </summary>
        private static void ReportSmells(List<string> scenes)
        {
            var sb = new System.Text.StringBuilder();

            if (string.IsNullOrEmpty(PlayerSettings.companyName) ||
                PlayerSettings.companyName == "DefaultCompany")
            {
                sb.Append("  · companyName 还是 DefaultCompany —— 玩家的存档会落到 ")
                  .Append("AppData/LocalLow/DefaultCompany/ 下，改个自己的名字更像个正经 Demo\n");
            }

            if (PlayerSettings.fullScreenMode == FullScreenMode.FullScreenWindow)
            {
                sb.Append("  · 全屏窗口模式启动：没有标题栏，别人想切窗口只能用 Alt+Tab\n");
            }

            if (!PlayerSettings.resizableWindow)
            {
                sb.Append("  · 窗口不可缩放（resizableWindow 关着）\n");
            }

            if (!PlayerSettings.runInBackground)
            {
                sb.Append("  · 切到后台会暂停（runInBackground 关着）—— 机器周期会停住\n");
            }

            if (QualitySettings.vSyncCount == 0)
            {
                sb.Append("  · 默认画质档「")
                  .Append(QualitySettings.names.Length > 0 ? QualitySettings.names[QualitySettings.GetQualityLevel()] : "?")
                  .Append("」的 vSync = 0：垂直同步关着，画面可能撕裂、显卡空转\n");
            }

            if (scenes.Contains("Assets/Scenes/SampleScene.unity"))
            {
                sb.Append("  · SampleScene 还在场景表里，但货舱沙盒已经下线 —— 没有任何关卡用它了\n");
            }

            if (sb.Length > 0)
                Debug.LogWarning("[DemoBuild] 打包前看一眼这几项（不影响出包）：\n" + sb);
        }
    }
}
