using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Audio = PSInventory.Core.Audio;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PSInventory.UI
{
    /// <summary>
    /// 开始菜单逻辑。UI 节点全部摆在 StartMenu.unity 场景里，可以在 Scene 视图里直接拖位置、
    /// 改字体和颜色。本脚本只做三件事：绑按钮事件、读写设置、切场景。
    ///
    /// 这样分工的原因：菜单是纯排版活儿，交给场景比交给代码直观得多 ——
    /// 调一个按钮的位置不用改脚本、不用重编译，选中 RectTransform 拖一下就行。
    ///
    /// 场景节点（都在 Canvas 下）：
    ///   Base                        整屏底色，挡住信箱边
    ///   Background                  背景图 + AspectRatioFitter（保持 1648:720）
    ///     Menu                      菜单整列（拖这一个节点整列一起动）
    ///       Title / Subtitle        标题文字
    ///       Btn_Start / Btn_Settings / Btn_Quit   三个按钮（各自带 Label 子节点）
    ///       Footer                  页脚
    ///   Settings                    设置遮罩
    ///     Panel                     面板本体
    ///       Title                   设置
    ///       VolumeLabel / VolumeValue / VolumeSlider    主音量
    ///       MusicLabel  / MusicValue  / MusicSlider     音乐
    ///       SfxLabel    / SfxValue    / SfxSlider       音效
    ///       FullscreenToggle        全屏
    ///       Btn_Back                返回
    ///
    /// 三档音量的分工：主音量调 AudioListener（整台机器），音乐/音效调各自的 Bus。
    /// 两者相乘，所以主音量拖到 0 就真的全静，音乐滑条不能绕过它。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StartMenu : MonoBehaviour
    {
        [Header("场景 UI —— 直接拖节点进来")]
        [SerializeField] private Button startButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button quitButton;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private Button backButton;
        [SerializeField] private Slider volumeSlider;
        [SerializeField] private TextMeshProUGUI volumeReadout;
        [SerializeField] private Slider musicSlider;
        [SerializeField] private TextMeshProUGUI musicReadout;
        [SerializeField] private Slider sfxSlider;
        [SerializeField] private TextMeshProUGUI sfxReadout;
        [SerializeField] private Toggle fullscreenToggle;

        [Header("开始游戏")]
        [Tooltip("要进的场景名。必须在 Build Settings 里登记。")]
        [SerializeField] private string gameSceneName = "LevelSelect";

        [Header("设置存档键")]
        [SerializeField] private string fullscreenKey = "PSInventory.Fullscreen";

        private bool starting;
        private bool settingsDirty;

        private void Awake()
        {
            LoadSettings();
            BindButtons();
            SyncSettingsUi();
        }

        private void OnApplicationQuit()
        {
            SaveIfDirty();
        }

        private void Update()
        {
            // Esc 只用来退出设置，不在主菜单上退出游戏 —— 误触代价太大。
            if (settingsPanel != null && settingsPanel.activeSelf
                && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                CloseSettings();
            }
        }

        // ─────────────────────── 绑定 ───────────────────────

        private void BindButtons()
        {
            if (startButton != null) startButton.onClick.AddListener(StartGame);
            else Debug.LogWarning("[StartMenu] 没绑开始按钮。", this);

            if (settingsButton != null) settingsButton.onClick.AddListener(OpenSettings);
            if (quitButton != null) quitButton.onClick.AddListener(QuitGame);
            if (backButton != null) backButton.onClick.AddListener(CloseSettings);

            BindSlider(volumeSlider, SetMasterVolume);
            BindSlider(musicSlider, SetMusicVolume);
            BindSlider(sfxSlider, SetSfxVolume);

            if (volumeSlider == null || musicSlider == null || sfxSlider == null)
                Debug.LogWarning("[StartMenu] 设置面板的滑条没绑全，对应的音量条不会生效。", this);

            if (fullscreenToggle != null) fullscreenToggle.onValueChanged.AddListener(SetFullscreen);
        }

        private static void BindSlider(Slider slider, UnityEngine.Events.UnityAction<float> onChanged)
        {
            if (slider != null) slider.onValueChanged.AddListener(onChanged);
        }

        private void SyncSettingsUi()
        {
            float master = Mathf.Clamp01(PlayerPrefs.GetFloat(Audio.PrefMaster, 0.8f));
            float music = Mathf.Clamp01(PlayerPrefs.GetFloat(Audio.PrefMusic, 0.8f));
            float sfx = Mathf.Clamp01(PlayerPrefs.GetFloat(Audio.PrefSfx, 0.8f));

            // SetValueWithoutNotify：同步界面时别再触发一遍 Set*，否则会平白写一次存档。
            if (volumeSlider != null) volumeSlider.SetValueWithoutNotify(master);
            if (musicSlider != null) musicSlider.SetValueWithoutNotify(music);
            if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(sfx);

            ShowReadout(volumeReadout, master);
            ShowReadout(musicReadout, music);
            ShowReadout(sfxReadout, sfx);

            if (fullscreenToggle != null)
                fullscreenToggle.SetIsOnWithoutNotify(PlayerPrefs.GetInt(fullscreenKey, 1) == 1);

            if (settingsPanel != null) settingsPanel.SetActive(false);
        }

        // ─────────────────────── 设置读写 ───────────────────────

        private void LoadSettings()
        {
            Audio.SetVolume(PlayerPrefs.GetFloat(Audio.PrefMaster, 0.8f));

            // 这里先试着把音乐/音效音量也压上去。第一次进游戏时播放器还没建好（它是
            // AfterSceneLoad 才引导的），所以这两行是空转；真正的兜底在 Audio.Bootstrap
            // 里又读了一遍存档，两处读的是同一份键，不会打架。
            Audio.SetMusicVolume(PlayerPrefs.GetFloat(Audio.PrefMusic, 0.8f));
            Audio.SetSfxVolume(PlayerPrefs.GetFloat(Audio.PrefSfx, 0.8f));

#if !UNITY_EDITOR
            // 编辑器里别改窗口模式，不然一进 Play 编辑器自己变全屏。
            Screen.fullScreen = PlayerPrefs.GetInt(fullscreenKey, 1) == 1;
#endif
        }

        private void SetMasterVolume(float value)
        {
            float v = Mathf.Clamp01(value);
            Audio.SetVolume(v);
            PlayerPrefs.SetFloat(Audio.PrefMaster, v);
            ShowReadout(volumeReadout, v);
            settingsDirty = true;
        }

        private void SetMusicVolume(float value)
        {
            float v = Mathf.Clamp01(value);
            Audio.SetMusicVolume(v);
            PlayerPrefs.SetFloat(Audio.PrefMusic, v);
            ShowReadout(musicReadout, v);
            settingsDirty = true;
        }

        private void SetSfxVolume(float value)
        {
            float v = Mathf.Clamp01(value);
            Audio.SetSfxVolume(v);
            PlayerPrefs.SetFloat(Audio.PrefSfx, v);
            ShowReadout(sfxReadout, v);
            settingsDirty = true;
        }

        private static void ShowReadout(TextMeshProUGUI readout, float value)
        {
            if (readout != null) readout.text = Mathf.RoundToInt(value * 100f) + "%";
        }

        /// <summary>
        /// 拖滑条时每帧都落盘太浪费（PlayerPrefs.Save 是真写文件），
        /// 所以只在关面板/退出时存一次。
        /// </summary>
        private void SaveIfDirty()
        {
            if (!settingsDirty) return;
            settingsDirty = false;
            PlayerPrefs.Save();
        }

        private void SetFullscreen(bool value)
        {
            PlayerPrefs.SetInt(fullscreenKey, value ? 1 : 0);
            PlayerPrefs.Save();
#if !UNITY_EDITOR
            Screen.fullScreen = value;
#endif
        }

        // ─────────────────────── 按钮行为 ───────────────────────

        private void StartGame()
        {
            if (starting) return;
            if (string.IsNullOrEmpty(gameSceneName))
            {
                Debug.LogError("[StartMenu] 没填目标场景名，开始游戏按钮不会生效。", this);
                return;
            }
            starting = true;
            SaveIfDirty();
            SceneManager.LoadScene(gameSceneName);
        }

        private void OpenSettings()
        {
            if (settingsPanel != null) settingsPanel.SetActive(true);
        }

        private void CloseSettings()
        {
            if (settingsPanel != null) settingsPanel.SetActive(false);
            SaveIfDirty();
        }

        private void QuitGame()
        {
            SaveIfDirty();
            Application.Quit();
#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#endif
        }
    }
}
