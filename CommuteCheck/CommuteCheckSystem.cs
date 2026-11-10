using System.Collections.Generic;
using System.Text;
using Game;
using Game.Buildings;
using Game.Citizens;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using CitizenPurpose = Game.Citizens.Purpose;

namespace CommuteCheck
{
    /// <summary>
    /// Diagnostic for the base-game bug "citizens stuck GoingToWork forever" (1.6.2f1).
    ///
    /// CitizenTravelPurposeSystem, on arrival with purpose GoingToWork, only changes the purpose
    /// when the citizen still has a Worker. Without one, the GoingToWork label stays. Every system
    /// that gives a citizen something to do skips citizens with a TravelPurpose
    /// (CitizenBehaviorSystem, TripNeededSystem, WorkerSystem's go-to-work query, StudentSystem),
    /// so the citizen stands in the building forever. Ways in: losing the job while a work trip
    /// starts, and FindSchoolSystem removing the job (when the worker enrolls) without clearing
    /// the label. The same applies to a "Working" label once the job is gone.
    ///
    /// This system only reads. It counts:
    ///  - workers by where they are now (at work, on the way, stuck, at home on or off shift),
    ///  - citizens labelled GoingToWork / Working with no job, and where they stand,
    ///  - how long every citizen sitting in a building with a travel label has been there,
    ///    by label, so other stuck labels show up too.
    /// Time sitting is tracked in memory only (reset on every city load).
    /// </summary>
    public partial class CommuteCheckSystem : GameSystemBase
    {
        private static bool s_Pending;
        private static bool s_PendingFix;
        public static string LastSummary { get; private set; } = "No scan yet.";
        public static void RequestScan() => s_Pending = true;
        public static void RequestFix() { s_Pending = true; s_PendingFix = true; }

        private const uint kAutoIntervalFrames = 21845;   // ~2 in-game hours (262144 frames per day)
        private const uint kFirstAutoDelayFrames = 2048;
        private const float kFramesPerMonth = 262144f;    // one in-game day is shown as a month
        private const int kSamples = 8;

        private SimulationSystem m_SimulationSystem;
        private TimeSystem m_TimeSystem;
        private CitySystem m_CitySystem;
        private PrefabSystem m_PrefabSystem;
        private EndFrameBarrier m_EndFrameBarrier;
        private int m_FixedTotal;
        private EntityQuery m_WorkerQuery;
        private EntityQuery m_LabelledQuery;
        private EntityQuery m_EconomyQuery;
        private EntityQuery m_TimeDataQuery;
        private uint m_LastAutoFrame;
        private int m_ScanCount;

        // Citizen sitting in a building with a travel label -> (label, first frame seen that way).
        private Dictionary<Entity, Seen> m_Sitting = new Dictionary<Entity, Seen>();
        private HashSet<Entity> m_LastStuck = new HashSet<Entity>();

        private struct Seen
        {
            public CitizenPurpose Purpose;
            public uint Since;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_TimeSystem = World.GetOrCreateSystemManaged<TimeSystem>();
            m_CitySystem = World.GetOrCreateSystemManaged<CitySystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_EndFrameBarrier = World.GetOrCreateSystemManaged<EndFrameBarrier>();
            m_WorkerQuery = GetEntityQuery(
                ComponentType.ReadOnly<Citizen>(),
                ComponentType.ReadOnly<Worker>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_LabelledQuery = GetEntityQuery(
                ComponentType.ReadOnly<Citizen>(),
                ComponentType.ReadOnly<TravelPurpose>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
            m_EconomyQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            m_TimeDataQuery = GetEntityQuery(ComponentType.ReadOnly<TimeData>());
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            s_Pending = false;
            s_PendingFix = false;
            m_FixedTotal = 0;
            LastSummary = Mod.VersionSupported
                ? "No scan yet."
                : $"Fix disabled: built for game {string.Join(" / ", Mod.kSupportedGameVersions)}, running {Mod.RunningGameVersion}. Scan still works.";
            m_Sitting.Clear();
            m_LastStuck.Clear();
            m_ScanCount = 0;
            m_LastAutoFrame = m_SimulationSystem.frameIndex - kAutoIntervalFrames + kFirstAutoDelayFrames;
        }

        protected override void OnUpdate()
        {
            uint frame = m_SimulationSystem.frameIndex;
            bool manual = s_Pending;
            bool fix = s_PendingFix;
            s_Pending = false;
            s_PendingFix = false;
            if (!manual)
            {
                if (frame - m_LastAutoFrame < kAutoIntervalFrames)
                    return;
                m_LastAutoFrame = frame;
                bool autoFix = Mod.Settings != null && Mod.Settings.AutoFix;
                if (Mod.Settings == null || (!Mod.Settings.AutoScan && !autoFix))
                    return;
                fix = autoFix;
            }
            fix = fix && Mod.VersionSupported;
            if (m_EconomyQuery.IsEmptyIgnoreFilter || m_TimeDataQuery.IsEmptyIgnoreFilter)
                return;

            try
            {
                Run(frame, manual, fix);
            }
            catch (System.Exception e)
            {
                Mod.log.Error($"Scan failed: {e}");
                LastSummary = "Scan failed, see the StuckWorkersFix log.";
            }
        }

        // ---------------------------------------------------------------- helpers

        private Entity HomeOf(Entity citizen)
        {
            if (!EntityManager.HasComponent<HouseholdMember>(citizen))
                return Entity.Null;
            Entity household = EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household;
            if (household != Entity.Null && EntityManager.HasComponent<PropertyRenter>(household))
                return EntityManager.GetComponentData<PropertyRenter>(household).m_Property;
            return Entity.Null;
        }

        private Entity BuildingOfWorkplace(Entity workplace)
        {
            if (workplace != Entity.Null && EntityManager.HasComponent<PropertyRenter>(workplace))
                return EntityManager.GetComponentData<PropertyRenter>(workplace).m_Property;
            return workplace;
        }

        private bool IsWorkplaceBuilding(Entity building)
        {
            if (building == Entity.Null || !EntityManager.Exists(building))
                return false;
            if (EntityManager.HasComponent<WorkProvider>(building))
                return true;   // city service buildings employ directly
            if (EntityManager.HasBuffer<Renter>(building))
            {
                DynamicBuffer<Renter> renters = EntityManager.GetBuffer<Renter>(building, true);
                for (int i = 0; i < renters.Length; i++)
                    if (EntityManager.HasComponent<WorkProvider>(renters[i].m_Renter))
                        return true;
            }
            return false;
        }

        private string Where(Entity citizen, Entity building, Entity home)
        {
            if (building == Entity.Null) return "nowhere";
            if (building == home) return "home";
            if (EntityManager.HasComponent<Game.Buildings.School>(building)) return "school";
            if (IsWorkplaceBuilding(building)) return "workplace";
            if (EntityManager.HasComponent<Game.Objects.OutsideConnection>(building)) return "outside connection";
            return "other";
        }

        private string NameOf(Entity building)
        {
            if (building == Entity.Null || !EntityManager.Exists(building) || !EntityManager.HasComponent<PrefabRef>(building))
                return "?";
            return m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(building).m_Prefab);
        }

        private static string Pct(int part, int whole) => whole > 0 ? (100f * part / whole).ToString("0.0") + "%" : "-";

        private static void Bump(Dictionary<string, int> d, string key)
        {
            d.TryGetValue(key, out int n);
            d[key] = n + 1;
        }

        private static string Join(Dictionary<string, int> d)
        {
            var parts = new List<string>();
            foreach (var kv in d) parts.Add(kv.Key + " " + kv.Value);
            parts.Sort();
            return parts.Count == 0 ? "-" : string.Join(", ", parts);
        }

        // ---------------------------------------------------------------- scan

        private void Run(uint frame, bool manual, bool fix)
        {
            m_ScanCount++;
            EconomyParameterData economy = m_EconomyQuery.GetSingleton<EconomyParameterData>();
            TimeData timeData = m_TimeDataQuery.GetSingleton<TimeData>();
            float timeOfDay = m_TimeSystem.normalizedTime;
            int population = 0;
            Entity city = m_CitySystem.City;
            if (city != Entity.Null && EntityManager.HasComponent<Population>(city))
                population = EntityManager.GetComponentData<Population>(city).m_Population;

            // ---- 1. Every citizen sitting in a building with a travel label: track how long.
            var nowSitting = new Dictionary<Entity, Seen>();
            using (NativeArray<Entity> labelled = m_LabelledQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in labelled)
                {
                    if (EntityManager.HasComponent<CurrentTransport>(c) || !EntityManager.HasComponent<CurrentBuilding>(c))
                        continue;
                    CitizenPurpose p = EntityManager.GetComponentData<TravelPurpose>(c).m_Purpose;
                    uint since = frame;
                    if (m_Sitting.TryGetValue(c, out Seen old) && old.Purpose == p)
                        since = old.Since;
                    nowSitting[c] = new Seen { Purpose = p, Since = since };
                }
            }
            m_Sitting = nowSitting;

            // ---- 2. Workers: where are they right now?
            int workers = 0, commuters = 0, sick = 0;
            int onShift = 0, atWork = 0, onTheWay = 0, stuckWithJob = 0, homeOnShift = 0, homeOffShift = 0, asleep = 0, busyOther = 0, elsewhere = 0;
            int onShiftAtWork = 0;
            var stuckWithJobWhere = new Dictionary<string, int>();
            var stuckEntities = new HashSet<Entity>();
            var toClear = new List<Entity>();   // the fix: travel labels to remove
            var samples = new StringBuilder();
            int sampleCount = 0;

            using (NativeArray<Entity> ents = m_WorkerQuery.ToEntityArray(Allocator.Temp))
            using (NativeArray<Citizen> cits = m_WorkerQuery.ToComponentDataArray<Citizen>(Allocator.Temp))
            using (NativeArray<Worker> wks = m_WorkerQuery.ToComponentDataArray<Worker>(Allocator.Temp))
            {
                for (int i = 0; i < ents.Length; i++)
                {
                    Entity c = ents[i];
                    Citizen citizen = cits[i];
                    Worker worker = wks[i];
                    workers++;
                    if ((citizen.m_State & CitizenFlags.Commuter) != 0) { commuters++; continue; }
                    if (EntityManager.HasComponent<HealthProblem>(c)) { sick++; continue; }

                    bool shift = !WorkerSystem.IsTodayOffDay(citizen, ref economy, frame, timeData, population)
                              && WorkerSystem.IsTimeToWork(citizen, worker, ref economy, timeOfDay);
                    if (shift) onShift++;

                    bool hasLabel = EntityManager.HasComponent<TravelPurpose>(c);
                    CitizenPurpose p = hasLabel ? EntityManager.GetComponentData<TravelPurpose>(c).m_Purpose : CitizenPurpose.None;
                    bool moving = EntityManager.HasComponent<CurrentTransport>(c);
                    Entity building = EntityManager.HasComponent<CurrentBuilding>(c)
                        ? EntityManager.GetComponentData<CurrentBuilding>(c).m_CurrentBuilding : Entity.Null;
                    Entity home = HomeOf(c);

                    if (hasLabel && p == CitizenPurpose.Working)
                    {
                        atWork++;
                        if (shift) onShiftAtWork++;
                    }
                    else if (hasLabel && p == CitizenPurpose.GoingToWork && moving)
                    {
                        onTheWay++;
                    }
                    else if (hasLabel && p == CitizenPurpose.GoingToWork)
                    {
                        // Has a job, sits in a building, still labelled GoingToWork.
                        // Arrival normally turns this into Working within moments, so only count it
                        // once it has sat like this since the previous scan.
                        if (m_Sitting.TryGetValue(c, out Seen s) && frame - s.Since >= kAutoIntervalFrames / 2)
                        {
                            stuckWithJob++;
                            stuckEntities.Add(c);
                            toClear.Add(c);
                            Entity workBuilding = BuildingOfWorkplace(worker.m_Workplace);
                            string where = building == workBuilding ? "own workplace" : Where(c, building, home);
                            Bump(stuckWithJobWhere, where);
                        }
                        else onTheWay++;
                    }
                    else if (!hasLabel && building != Entity.Null && building == home)
                    {
                        if (shift) homeOnShift++; else homeOffShift++;
                    }
                    else if (hasLabel && p == CitizenPurpose.Sleeping)
                    {
                        asleep++;
                    }
                    else if (hasLabel)
                    {
                        busyOther++;
                    }
                    else
                    {
                        elsewhere++;
                    }
                }
            }

            // ---- 3. Citizens labelled GoingToWork / Working with no job at all.
            int noJobTotal = 0, noJobMoving = 0, noJobStudents = 0;
            var noJobWhere = new Dictionary<string, int>();
            var noJobLabel = new Dictionary<string, int>();
            var noJobAge = new Dictionary<string, int>();
            using (NativeArray<Entity> labelled = m_LabelledQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in labelled)
                {
                    if (EntityManager.HasComponent<Worker>(c))
                        continue;
                    CitizenPurpose p = EntityManager.GetComponentData<TravelPurpose>(c).m_Purpose;
                    if (p != CitizenPurpose.GoingToWork && p != CitizenPurpose.Working)
                        continue;
                    if (EntityManager.HasComponent<CurrentTransport>(c)) { noJobMoving++; continue; }

                    noJobTotal++;
                    stuckEntities.Add(c);
                    toClear.Add(c);
                    Bump(noJobLabel, p == CitizenPurpose.GoingToWork ? "GoingToWork" : "Working");
                    if (EntityManager.HasComponent<Game.Citizens.Student>(c)) noJobStudents++;
                    Entity building = EntityManager.HasComponent<CurrentBuilding>(c)
                        ? EntityManager.GetComponentData<CurrentBuilding>(c).m_CurrentBuilding : Entity.Null;
                    Entity home = HomeOf(c);
                    Bump(noJobWhere, Where(c, building, home));
                    Bump(noJobAge, EntityManager.GetComponentData<Citizen>(c).GetAge().ToString());

                    if (sampleCount < kSamples)
                    {
                        sampleCount++;
                        float months = m_Sitting.TryGetValue(c, out Seen s) ? (frame - s.Since) / kFramesPerMonth : 0f;
                        samples.AppendLine($"    citizen {c.Index}:{c.Version} label {p}, in {NameOf(building)} (entity {building.Index}:{building.Version}), "
                            + $"{Where(c, building, home)}, student {EntityManager.HasComponent<Game.Citizens.Student>(c)}, seen sitting {months:0.00} months");
                    }
                }
            }

            // ---- 4. Change since last scan.
            int newStuck = 0, freed = 0;
            foreach (Entity e in stuckEntities) if (!m_LastStuck.Contains(e)) newStuck++;
            foreach (Entity e in m_LastStuck) if (!stuckEntities.Contains(e)) freed++;
            bool firstScan = m_LastStuck.Count == 0 && m_ScanCount == 1;
            m_LastStuck = stuckEntities;

            // ---- 5. Long sitters by label (anything sitting with a label for over a month).
            var longByLabel = new SortedDictionary<string, int[]>();   // label -> [over 1 month, over 3 months]
            foreach (var kv in m_Sitting)
            {
                float months = (frame - kv.Value.Since) / kFramesPerMonth;
                if (months < 1f) continue;
                string key = kv.Value.Purpose.ToString();
                if (!longByLabel.TryGetValue(key, out int[] n)) longByLabel[key] = n = new int[2];
                n[0]++;
                if (months >= 3f) n[1]++;
            }

            // ---- 6. The fix (optional). Removing the leftover label is all it takes: the game's own
            // systems then treat the citizen like anyone else. Without a job: CitizenBehaviorSystem
            // sends them home or wherever they want to go (the same cleanup the game itself runs when
            // a save is loaded, RequiredComponentSystem). With a job: WorkerSystem sends them to
            // their actual workplace at their next shift. Students then go to school again.
            int fixedNow = 0;
            if (fix && toClear.Count > 0)
            {
                EntityCommandBuffer buffer = m_EndFrameBarrier.CreateCommandBuffer();
                foreach (Entity c in toClear)
                {
                    if (!EntityManager.Exists(c) || !EntityManager.HasComponent<TravelPurpose>(c))
                        continue;
                    buffer.RemoveComponent<TravelPurpose>(c);
                    m_Sitting.Remove(c);
                    m_LastStuck.Remove(c);
                    fixedNow++;
                }
                m_FixedTotal += fixedNow;
            }

            // ---- Report
            int hour = (int)(timeOfDay * 24f);
            int minute = (int)((timeOfDay * 24f - hour) * 60f);
            int residentWorkers = workers - commuters;
            var sb = new StringBuilder();
            sb.AppendLine($"=== Commute Check scan #{m_ScanCount} ({(manual ? "manual" : "auto")}), in-game time {hour:00}:{minute:00}, frame {frame}, population {population}");
            sb.AppendLine($"  Workers: {workers} employed ({commuters} commuters from outside, {sick} sick or injured, not counted below).");
            int counted = residentWorkers - sick;
            sb.AppendLine($"  Resident workers right now ({counted}):");
            sb.AppendLine($"    at work                 {atWork} ({Pct(atWork, counted)})");
            sb.AppendLine($"    on the way to work      {onTheWay}");
            sb.AppendLine($"    STUCK going to work     {stuckWithJob}  [{Join(stuckWithJobWhere)}]");
            sb.AppendLine($"    at home, on shift now   {homeOnShift}");
            sb.AppendLine($"    at home, off shift      {homeOffShift}");
            sb.AppendLine($"    asleep                  {asleep}");
            sb.AppendLine($"    out (shopping, leisure, other trips) {busyOther}");
            sb.AppendLine($"    elsewhere, no label     {elsewhere}");
            sb.AppendLine($"  On shift now: {onShift}, of which at work: {onShiftAtWork} ({Pct(onShiftAtWork, onShift)}).");
            sb.AppendLine($"  NO JOB but labelled going to work / working, standing in a building: {noJobTotal}"
                + $"  (students among them {noJobStudents}; {noJobMoving} more still moving)");
            if (noJobTotal > 0)
            {
                sb.AppendLine($"    label: {Join(noJobLabel)}");
                sb.AppendLine($"    standing in: {Join(noJobWhere)}");
                sb.AppendLine($"    age: {Join(noJobAge)}");
                sb.Append(samples);
            }
            int stuckAll = stuckWithJob + noJobTotal;
            sb.AppendLine(firstScan
                ? $"  Stuck in total: {stuckAll} (first scan; change shows from the next one)."
                : $"  Stuck in total: {stuckAll}; new since last scan {newStuck}, freed since last scan {freed}.");
            sb.AppendLine($"  Sitting in a building with the same label for over a month (tracked since load, {m_Sitting.Count} sitting with a label now):");
            if (longByLabel.Count == 0)
                sb.AppendLine("    none yet (needs about a month of play after loading)");
            foreach (var kv in longByLabel)
                sb.AppendLine($"    {kv.Key,-20} {kv.Value[0]} over 1 month, {kv.Value[1]} over 3 months");

            if (fix)
                sb.AppendLine($"  FIX: released {fixedNow} stuck citizens now ({m_FixedTotal} since load). The next scan shows what is left.");
            // Manual scans always log; automatic runs only with Detailed log on (keeps the log small).
            if (manual || (Mod.Settings != null && Mod.Settings.AutoScan))
                Mod.log.Info(sb.ToString());

            LastSummary = $"{hour:00}:{minute:00} · stuck {stuckAll} (no job {noJobTotal}, with job {stuckWithJob})"
                + (firstScan ? "" : $", +{newStuck} new, {freed} freed")
                + $" · at work {atWork} of {counted} resident workers ({Pct(atWork, counted)}) · on shift {onShift}, at work {onShiftAtWork}"
                + (fix ? $" · released {fixedNow} now, {m_FixedTotal} since load" : "");
        }
    }
}
