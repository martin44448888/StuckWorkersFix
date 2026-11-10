using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;

namespace CommuteCheck
{
    // Saved as ModsSettings/StuckWorkersFix/StuckWorkersFix.coc in the game's user folder.
    // The class name must be unique among all mods (the game looks a changed option up by the
    // settings class's type name), so it isn't the template's plain "Setting".
    [FileLocation("ModsSettings/StuckWorkersFix/StuckWorkersFix")]
    [SettingsUITabOrder(kSection, kGuideSection)]
    [SettingsUIGroupOrder(kScanGroup, kFixGroup, kGuideBug, kGuideFix, kGuideLoad, kGuideSafe)]
    [SettingsUIShowGroupName(kScanGroup, kFixGroup, kGuideBug, kGuideFix, kGuideLoad, kGuideSafe)]
    public class StuckWorkersSettings : ModSetting
    {
        public const string kSection = "Main";
        public const string kScanGroup = "Scan";
        public const string kFixGroup = "Fix";

        // "Guide" tab: read-only help text.
        public const string kGuideSection = "Guide";
        public const string kGuideBug = "GuideBug";
        public const string kGuideFix = "GuideFix";
        public const string kGuideLoad = "GuideLoad";
        public const string kGuideSafe = "GuideSafe";

        public StuckWorkersSettings(IMod mod) : base(mod) { }

        [SettingsUIButton]
        [SettingsUISection(kSection, kScanGroup)]
        public bool Scan { set { CommuteCheckSystem.RequestScan(); } }

        [SettingsUISection(kSection, kScanGroup)]
        public string LastResult => CommuteCheckSystem.LastSummary;

        [SettingsUISection(kSection, kScanGroup)]
        public bool AutoScan { get; set; } = false;

        // Greys out the fix controls when the game version isn't one this build was checked on.
        public bool FixDisabled() => !Mod.VersionSupported;

        [SettingsUIButton]
        [SettingsUISection(kSection, kFixGroup)]
        [SettingsUIDisableByCondition(typeof(StuckWorkersSettings), nameof(FixDisabled))]
        public bool FixNow { set { CommuteCheckSystem.RequestFix(); } }

        [SettingsUISection(kSection, kFixGroup)]
        [SettingsUIDisableByCondition(typeof(StuckWorkersSettings), nameof(FixDisabled))]
        public bool AutoFix { get; set; } = true;

        // Guide blocks. Read-only, so they aren't saved; each one's label (in LocaleEN) is shown as its own block.
        [SettingsUISection(kGuideSection, kGuideBug)] [SettingsUIMultilineText] public string GuideBug1 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideBug)] [SettingsUIMultilineText] public string GuideBug2 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideFix)] [SettingsUIMultilineText] public string GuideFix1 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideFix)] [SettingsUIMultilineText] public string GuideFix2 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideLoad)] [SettingsUIMultilineText] public string GuideLoad1 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideLoad)] [SettingsUIMultilineText] public string GuideLoad2 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideSafe)] [SettingsUIMultilineText] public string GuideSafe1 => string.Empty;
        [SettingsUISection(kGuideSection, kGuideSafe)] [SettingsUIMultilineText] public string GuideSafe2 => string.Empty;

        public override void SetDefaults()
        {
            AutoScan = false;
            AutoFix = true;
        }
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly StuckWorkersSettings m_Setting;
        public LocaleEN(StuckWorkersSettings setting) { m_Setting = setting; }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Stuck Workers Fix" },
                { m_Setting.GetOptionTabLocaleID(StuckWorkersSettings.kSection), "Main" },
                { m_Setting.GetOptionGroupLocaleID(StuckWorkersSettings.kScanGroup), "Diagnose" },
                { m_Setting.GetOptionGroupLocaleID(StuckWorkersSettings.kFixGroup), "Fix" },

                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.Scan)), "Scan now" },
                { m_Setting.GetOptionDescLocaleID(nameof(StuckWorkersSettings.Scan)),
                    "Counts citizens stuck \"going to work\", and where the city's workers are right now. Full details go to the StuckWorkersFix log in the game's Logs folder. Runs when the game is unpaused." },

                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.LastResult)), "Last result" },
                { m_Setting.GetOptionDescLocaleID(nameof(StuckWorkersSettings.LastResult)), "Summary of the last scan. Reopen options to refresh." },

                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.AutoScan)), "Detailed log" },
                { m_Setting.GetOptionDescLocaleID(nameof(StuckWorkersSettings.AutoScan)),
                    "Every ~2 in-game hours, writes a full report to the StuckWorkersFix log (where workers are, how many are stuck, how many were released), so you can follow the stuck pool over time. Off by default: a long session can grow the log by several hundred KB. Scan now always writes its report." },

                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.FixNow)), "Release stuck citizens now" },
                { m_Setting.GetOptionDescLocaleID(nameof(StuckWorkersSettings.FixNow)),
                    "Scans, then releases stuck citizens: those without a job still labelled \"going to work\" or \"working\", and those with a job who have stood still in a building labelled \"going to work\" for over an in-game hour. The game then sends them home, to school or to their real job, as it does for everyone else. Runs when the game is unpaused." },

                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.AutoFix)), "Release stuck citizens automatically" },
                { m_Setting.GetOptionDescLocaleID(nameof(StuckWorkersSettings.AutoFix)),
                    "Every ~2 in-game hours, releases stuck citizens as above, so the stuck pool never builds up. On by default. Writes nothing to the log unless Detailed log is on." },

                // Guide tab
                { m_Setting.GetOptionTabLocaleID(StuckWorkersSettings.kGuideSection), "Guide" },

                { m_Setting.GetOptionGroupLocaleID(StuckWorkersSettings.kGuideBug), "The bug" },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideBug1)),
                    "A cim heading to work carries a \"going to work\" label until they arrive. If they lose the job during the trip (laid off, the company closes, or they leave it to enroll in school), the game never clears the label. Everything that gives a cim their next task skips anyone with a travel label, so they stand in that building for good. A leftover \"working\" label after the job is gone does the same." },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideBug2)),
                    "The stuck pool grows the longer you play. Students among them stop going to school, and rehired cims can hold a job they never show up for. Empty-looking offices are mostly vanilla's day-off system though, not this bug." },

                { m_Setting.GetOptionGroupLocaleID(StuckWorkersSettings.kGuideFix), "What the fix does" },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideFix1)),
                    "It removes the leftover label, nothing else. No teleporting, no deleting: the game's own systems then send the cim home, to school or to their real job." },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideFix2)),
                    "Time standing still is tracked from when the city loads, so cims with a job are picked up from the second scan on (about 2 in-game hours in). Cims without a job are released right away." },

                { m_Setting.GetOptionGroupLocaleID(StuckWorkersSettings.kGuideLoad), "Loading a save" },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideLoad1)),
                    "The game clears these labels itself every time a save is loaded, which is the same thing this mod does. That is why the whole backlog heads off at once in the first in-game hours after loading. With automatic release on, the backlog never builds up, so there is little left to release on load." },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideLoad2)),
                    "So you don't strictly need this mod: short sessions never build a big pool. It matters most in long sessions and large cities." },

                { m_Setting.GetOptionGroupLocaleID(StuckWorkersSettings.kGuideSafe), "Safe to remove, game versions, under the hood" },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideSafe1)),
                    "Nothing is stored in your save; what the mod tracks lives in memory and starts over on every load. Add or remove it any time. The fix only runs on game versions it was checked on; after a new patch the fix greys out until the mod is updated, while scanning keeps working." },
                { m_Setting.GetOptionLabelLocaleID(nameof(StuckWorkersSettings.GuideSafe2)),
                    "Under the hood: reads each citizen's travel label, job and current building, and removes the leftover travel label from stuck ones. It doesn't replace any game system. Mods that rewrite citizen schedules or trip logic could interact with it." },
            };
        }

        public void Unload() { }
    }
}
