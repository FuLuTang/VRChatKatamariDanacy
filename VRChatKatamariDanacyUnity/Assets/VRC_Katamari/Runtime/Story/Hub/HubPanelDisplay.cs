using UdonSharp;
using UnityEngine;
using TMPro;
using UnityEngine.UI;
using VRCKatamari.Hub;

namespace VRCKatamari.Story.Hub
{
    /// <summary>
    /// Writes every text of the hub's wall panels - level cards, the south panel's how-to-play
    /// and settings pages, credits - in the player's language, draws the settings controls
    /// (selected segment, switch position, value meter, "just changed" highlight) from the
    /// stored values, and redraws when a setting or a record changes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Display only: it never starts, returns or changes a setting. The words are
    /// <see cref="HubPanelTextMath"/>'s; the values come from <see cref="HubSettingsHost"/>
    /// and <see cref="HubRecordBook"/>, which call <c>OnHubSettingsChanged</c> /
    /// <c>OnHubRecordsChanged</c> on this behaviour. The per-level goal arrays are written by
    /// the hub assembler from the same plan that fills the round controller's table, in
    /// launcher order. The south panel's fixed words are one table (<c>staticTexts</c> with
    /// <c>staticTextKeys</c>) rewritten only when the language changes; the settings controls
    /// are redrawn on every change, with <see cref="HubPanelMath"/> deciding what each shows.
    /// Every text reference is optional; a missing one is skipped. The texts are
    /// TextMeshPro labels on the boards' world-space canvases (HUB_ROOM.md); writing a label
    /// only when its string changed keeps TMP mesh rebuilds to real changes.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class HubPanelDisplay : UdonSharpBehaviour
    {
        [SerializeField] private HubSettingsHost settings;
        [SerializeField] private HubRecordBook records;

        [Header("Level cards (launcher order)")]
        [SerializeField] private string[] levelNames;
        [SerializeField] private int[] levelGoalTypes;
        [SerializeField] private float[] levelTargetDiameters;
        [SerializeField] private int[] levelTargetCounts;
        [SerializeField] private string[] levelCountKinds;
        [SerializeField] private float[] levelTimeLimits;
        [SerializeField] private TextMeshProUGUI[] levelNameTexts;
        [SerializeField] private TextMeshProUGUI[] levelGoalTexts;
        [SerializeField] private TextMeshProUGUI[] levelRecordTexts;
        [SerializeField] private TextMeshProUGUI[] levelStartTexts;

        [Header("Panel texts")]
        [SerializeField] private TextMeshProUGUI levelsTitle;
        [SerializeField] private TextMeshProUGUI creditsText;

        [Header("South panel")]
        [Tooltip("Page switcher; told when the saved records change (it may open on the settings page).")]
        [SerializeField] private HubPanelPager pager;

        [Tooltip("Motion for the 'just changed' highlight; optional.")]
        [SerializeField] private HubPanelFx fx;

        [Tooltip("Fixed words of the south panel; staticTextKeys[i] is the HubPanelTextMath key of staticTexts[i].")]
        [SerializeField] private TextMeshProUGUI[] staticTexts;
        [SerializeField] private int[] staticTextKeys;

        [Tooltip("The 'Move' boxes of the VR picture: original two-stick and simple; the one matching the control mode shows.")]
        [SerializeField] private GameObject moveTankBox;
        [SerializeField] private GameObject moveSimpleBox;
        [SerializeField] private TextMeshProUGUI moveTankHeading;
        [SerializeField] private TextMeshProUGUI moveSimpleHeading;

        [Header("Settings controls (HubSettingsMath id order)")]
        [SerializeField] private TextMeshProUGUI[] settingLabelTexts;
        [SerializeField] private TextMeshProUGUI[] settingDescTexts;
        [SerializeField] private TextMeshProUGUI[] settingValueTexts;

        [Tooltip("Meter fill (a left-anchored Image) of each stepper; null elsewhere.")]
        [SerializeField] private RectTransform[] settingMeterFills;
        [Tooltip("Full width of that meter's track in canvas units.")]
        [SerializeField] private float[] settingMeterWidths;

        [Tooltip("Per setting, MaxOptions slots (id * 3 + option): shown while that option is the value. Segments: the selected look; switches: the off (0) and on (1) pictures.")]
        [SerializeField] private GameObject[] settingOptionViews;

        [Tooltip("The gold block behind a stepper's value; flashes when the value changes.")]
        [SerializeField] private Image[] settingFlashes;

        private int drawnLanguage = -1;
        private int[] shownSteps;
        private bool settingsDrawn;

        private void Start()
        {
            Redraw();
        }

        public void OnHubSettingsChanged()
        {
            Redraw();
        }

        public void OnHubRecordsChanged()
        {
            Redraw();
            if (pager != null) pager.OnRecordsChanged();
        }

        public void Redraw()
        {
            int lang = settings != null ? settings.GetLanguage() : HubSettingsMath.LangZh;
            int mode = settings != null ? settings.GetControlMode() : 0;

            Set(levelsTitle, HubPanelTextMath.Text(HubPanelTextMath.TitleLevels, lang));
            Set(creditsText, HubPanelTextMath.Text(HubPanelTextMath.Credits, lang) + " · "
                + HubPanelTextMath.Text(HubPanelTextMath.Version, lang));
            if (lang != drawnLanguage)
            {
                drawnLanguage = lang;
                DrawStaticTexts(lang);
            }
            DrawMoveBoxes(mode);

            int levels = levelNames == null ? 0 : levelNames.Length;
            for (int i = 0; i < levels; i++)
            {
                int goal = PickInt(levelGoalTypes, i);
                SetAt(levelNameTexts, i, levelNames[i]);
                SetAt(levelGoalTexts, i, HubPanelTextMath.GoalLine(goal, PickFloat(levelTargetDiameters, i),
                    PickInt(levelTargetCounts, i), PickFloat(levelTimeLimits, i),
                    levelCountKinds != null && i < levelCountKinds.Length ? levelCountKinds[i] : "", lang));
                SetAt(levelStartTexts, i, HubPanelTextMath.Text(HubPanelTextMath.StartTag, lang));
                bool recorded = records != null && records.IsLevelRecorded(i);
                bool has = records != null && records.HasRecord(i);
                SetAt(levelRecordTexts, i, HubPanelTextMath.RecordLines(recorded, has,
                    has ? records.GetBestDiameterM(i) : 0f, has ? records.GetBestCount(i) : 0,
                    has ? records.GetLastDiameterM(i) : 0f, has ? records.GetLastCount(i) : 0,
                    has ? records.GetPlays(i) : 0, lang));
            }

            DrawSettings(lang);
        }

        // The fixed words of the south panel, one table.
        private void DrawStaticTexts(int lang)
        {
            if (staticTexts == null || staticTextKeys == null) return;
            for (int i = 0; i < staticTexts.Length && i < staticTextKeys.Length; i++)
            {
                Set(staticTexts[i], HubPanelTextMath.Text(staticTextKeys[i], lang));
            }
            Set(moveTankHeading, HubPanelTextMath.MoveHeading(0, lang));
            Set(moveSimpleHeading, HubPanelTextMath.MoveHeading(1, lang));
        }

        private void DrawMoveBoxes(int mode)
        {
            if (moveTankBox != null && moveTankBox.activeSelf != (mode != 1)) moveTankBox.SetActive(mode != 1);
            if (moveSimpleBox != null && moveSimpleBox.activeSelf != (mode == 1)) moveSimpleBox.SetActive(mode == 1);
        }

        private void DrawSettings(int lang)
        {
            if (shownSteps == null) shownSteps = new int[HubSettingsMath.Count];
            for (int id = 0; id < HubSettingsMath.Count; id++)
            {
                int step = settings != null ? settings.GetSetting(id) : HubSettingsMath.Default(id);
                SetAt(settingLabelTexts, id, HubPanelTextMath.SettingLabel(id, lang));
                SetAt(settingDescTexts, id, HubPanelTextMath.SettingDesc(id, lang));
                SetAt(settingValueTexts, id, HubPanelTextMath.SettingValue(id, step, lang));
                DrawMeter(id, step);
                for (int option = 0; option < HubPanelMath.MaxOptions; option++)
                {
                    int slot = id * HubPanelMath.MaxOptions + option;
                    if (settingOptionViews == null || slot >= settingOptionViews.Length) break;
                    GameObject view = settingOptionViews[slot];
                    if (view == null) continue;
                    bool on = HubPanelMath.OptionShown(id, step, option);
                    if (view.activeSelf != on) view.SetActive(on);
                }
                if (fx != null && settingFlashes != null && id < settingFlashes.Length
                    && HubPanelMath.ShouldFlash(!settingsDrawn, shownSteps[id], step))
                {
                    fx.Flash(settingFlashes[id]);
                }
                shownSteps[id] = step;
            }
            settingsDrawn = true;
        }

        private void DrawMeter(int id, int step)
        {
            if (settingMeterFills == null || id >= settingMeterFills.Length) return;
            RectTransform fill = settingMeterFills[id];
            if (fill == null) return;
            float fraction = HubPanelMath.MeterFraction(id, step);
            if (fraction < 0f) return;
            float full = settingMeterWidths != null && id < settingMeterWidths.Length ? settingMeterWidths[id] : 0f;
            Vector2 size = fill.sizeDelta;
            float width = full * fraction;
            if (Mathf.Abs(size.x - width) < 0.01f) return;
            size.x = width;
            fill.sizeDelta = size;
        }

        private static void Set(TextMeshProUGUI text, string value)
        {
            if (text == null) return;
            if (text.text != value) text.text = value;
        }

        private static void SetAt(TextMeshProUGUI[] texts, int index, string value)
        {
            if (texts == null || index < 0 || index >= texts.Length) return;
            Set(texts[index], value);
        }

        private static int PickInt(int[] values, int index)
        {
            if (values == null || index < 0 || index >= values.Length) return 0;
            return values[index];
        }

        private static float PickFloat(float[] values, int index)
        {
            if (values == null || index < 0 || index >= values.Length) return 0f;
            return values[index];
        }
    }
}
