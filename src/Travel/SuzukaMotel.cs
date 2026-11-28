using System.Collections;
using HarmonyLib;
using Pathfinding;
using UnityEngine;

namespace UmamusumeCompanion
{
    public partial class CompanionDriver
    {
        bool? soloRoll;
        bool offeredSolo;
        int soloCountry;
        MotelLogicC soloMotel;
        internal bool SoloTrip => soloCountry != 0;
        internal static string SoloMessage => GameText.Choose("Meet Suzuka at the next motel",
            "Сузука ждёт встречи у мотеля в следующем городе");

        internal static int DestinationCountry()
        {
            var route = RouteGeneratorC.Global;
            if (!route) return 0;
            int next = route.routeLevel + (route.drivingTowardsHome || route.routeLevel == 6 ? -1 : 1);
            return next >= 1 && next <= 6 ? next : 0;
        }

        bool PlannedReverse(UncleLogicC u)
        {
            Vector3 across;
            RunExit(u, out across);
            return Vector3.Dot(runPath[runApproachCount] - runPath[runApproachCount - 1],
                Vector3.Cross(across, Vector3.up)) < 0f;
        }

        void LeaveForMotel()
        {
            roadRun = RunPhase.Away;
            outState = Out.Wait;
            gestures.RunMode = false;
            gestures.WalkBlend = 0f;
            var ai = GetComponent<AIPath>();
            if (ai) { ai.canMove = false; ai.target = null; }
            var cc = GetComponent<CharacterController>();
            if (cc)
            {
                cc.enabled = false;
                if (savedRunRadius > 0f) cc.radius = savedRunRadius;
            }
            savedRunRadius = 0f;
            // Jalopy keeps its absent passenger below the map. Keep the tagged actor
            // alive for border scripts without rebuilding its skinned meshes on arrival.
            var away = transform.position;
            away.y = -1000f;
            if (ai) ai.Teleport(away);
            else transform.position = away;
            runSegment = null;
            runPath.Clear();
            soloMotel = null;
        }

        internal MotelLogicC ArrivalMotel(RouteGeneratorC route)
        {
            if (roadRun == RunPhase.AtMotel && soloMotel) return soloMotel;
            // The generator points firstSegmentTarget at the arrival hub when it
            // spawns it. spawnedHub and the uncle's motel can still be the town of departure.
            var hub = route.firstSegmentTarget ? route.firstSegmentTarget.GetComponentInParent<Hub_CitySpawnC>() : null;
            if (!hub || hub.wakeUpInTown || hub.countryHUBCode != soloCountry || !hub.spawnedMotel) return null;
            var building = hub.spawnedMotel.GetComponent<MotelParentC>();
            if (!building || !building.motelLogic) return null;
            return building.motelLogic.GetComponent<MotelLogicC>();
        }

        void UpdateSoloMotel(UncleLogicC u)
        {
            u.readyToBoard = false;
            var route = RouteGeneratorC.Global;
            if (!route || !u.player) return;
            if (roadRun == RunPhase.Away || !soloMotel)
            {
                soloMotel = ArrivalMotel(route);
            }
            if (!soloMotel || !soloMotel.lobbyNode) return;
            var ai = GetComponent<AIPath>();
            var player = u.player.transform.position;
            if (roadRun == RunPhase.Away)
            {
                Vector3 point = MorningWalk.EntranceWaitPoint(soloMotel);
                if ((player - point).sqrMagnitude > 200f * 200f) return;
                var arrival = point + Vector3.up * 0.15f;
                if (ai) ai.Teleport(arrival);
                else transform.position = arrival;
                Vector3 facing = Flat(player - point);
                if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(facing);
                u.motel = soloMotel.gameObject;
                u.withinRangeOfMotel = u.hasSpokenWithinRangeOfMotel = true;
                var cc = GetComponent<CharacterController>();
                if (cc) cc.enabled = true;
                CenterOverController();
                lastFrame = -1;
                roadRun = RunPhase.AtMotel;
            }
            bool metOnFoot = !PlayerSat() && (player - transform.position).sqrMagnitude <= 10f * 10f;
            if (!metOnFoot && !soloMotel.hasPaid) return;

            // Hand the actor back to the native lobby / room / morning sequence.
            // Out.InCar is the outing's inactive state, even when the game owns her on foot.
            var motel = soloMotel;
            soloMotel = null;
            EndRoadRun();
            outState = Out.InCar;
            u.hasSaidLetsCheckIn = true;
            if (metOnFoot && remarks != null) StartCoroutine(GreetAfterSoloRun(u, motel));
            if (ai)
            {
                ai.canMove = true;
                if (!motel.hasPaid) ai.target = motel.lobbyNode;
            }
        }

        IEnumerator GreetAfterSoloRun(UncleLogicC u, MotelLogicC motel)
        {
            // Give an existing line time to finish while the two are still together.
            float until = Time.time + 10f;
            while (u && motel && u.motel == motel.gameObject && !motel.hasSlept && !SoloTrip
                && u.player && !PlayerSat() && (u.player.transform.position - transform.position).sqrMagnitude <= 10f * 10f)
            {
                if (remarks.CanSay(u))
                {
                    yield return StartCoroutine(remarks.Say(u, GameText.Choose(
                        "There you are. I could have kept running a little longer.",
                        "А вот и ты. Я бы ещё немного пробежала.")));
                    yield break;
                }
                if (Time.time >= until) yield break;
                yield return null;
            }
        }

        internal static bool RunningAlone(UncleLogicC actor)
        {
            var driver = actor ? actor.GetComponent<CompanionDriver>() : null;
            return driver && driver.SoloTrip;
        }

        internal static void PatchSoloTrip(Harmony harmony)
        {
            var gate = new HarmonyMethod(typeof(CompanionDriver), nameof(SoloCoroutine));
            harmony.Patch(AccessTools.Method(typeof(UncleLogicC), "UncleEnterCar"), prefix: gate);
            harmony.Patch(AccessTools.Method(typeof(UncleLogicC), "DialogueCheck"), prefix: gate);
            harmony.Patch(AccessTools.Method(typeof(UncleLogicC), "InterruptCheck"),
                prefix: new HarmonyMethod(typeof(CompanionDriver), nameof(SoloInterrupt)));
        }

        static bool SoloInterrupt(UncleLogicC __instance)
        {
            if (!RunningAlone(__instance)) return true;
            __instance.canSpeak = false;
            return false;
        }

        static bool SoloCoroutine(UncleLogicC __instance, ref IEnumerator __result)
        {
            if (!RunningAlone(__instance)) return true;
            __instance.canSpeak = false;
            __result = EmptySoloCoroutine();
            return false;
        }

        static IEnumerator EmptySoloCoroutine() { yield break; }
    }
}
