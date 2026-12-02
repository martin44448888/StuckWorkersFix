using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace CommuteCheck
{
    public class Mod : IMod
    {
        public static ILog log = LogManager.GetLogger("StuckWorkersFix").SetShowsErrorsInUI(false);
        public static StuckWorkersSettings Settings;

        // The fix only runs on the game versions this build was checked against. After a game patch,
        // re-test (Paradox may have fixed the bug), update this list, and rebuild. Scan always works.
        public static readonly string[] kSupportedGameVersions = { "1.6.2f1", "1.6.3f1", "1.6.4f1", "1.7.0f1" };
        public static string RunningGameVersion { get; private set; } = "?";
        public static bool VersionSupported { get; private set; }

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));

            RunningGameVersion = Game.Version.current.shortVersion;
            VersionSupported = System.Array.IndexOf(kSupportedGameVersions, RunningGameVersion) >= 0;
            if (VersionSupported)
                log.Info($"Game version {RunningGameVersion} supported; fix available.");
            else
                log.Warn($"Built for game version {string.Join(" / ", kSupportedGameVersions)}, running on {RunningGameVersion}. " +
                         "The fix is disabled; Scan still works.");

            Settings = new StuckWorkersSettings(this);
            Settings.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
            AssetDatabase.global.LoadSettings("StuckWorkersFix", Settings, new StuckWorkersSettings(this));

            updateSystem.UpdateAt<CommuteCheckSystem>(SystemUpdatePhase.GameSimulation);
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
            Settings?.UnregisterInOptionsUI();
            Settings = null;
        }
    }
}
