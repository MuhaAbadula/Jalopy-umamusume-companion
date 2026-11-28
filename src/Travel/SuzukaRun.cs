using System.Collections.Generic;
using Pathfinding;
using UnityEngine;

namespace UmamusumeCompanion
{
    public sealed partial class Life
    {
        internal float RunWave;
        void PoseRunWave()
        {
            if (RunWave <= 0f || armR == null) return;
            Vector3 forward, up;
            Facing(out forward, out up);
            Vector3 right = Vector3.Cross(up, forward);
            float swing = Mathf.Sin(Time.time * 10f);
            float length = ArmLen(armR);
            var wrist = armR.Upper.position + length * (up * 0.60f + right * (0.33f + swing * 0.16f) + forward * 0.22f);
            SolveArm(armR, wrist, right - up * 0.4f, RunWave);
            MornAimHand(armR, (up + swing * 0.3f * right).normalized, -right, RunWave);
            PoseFingers(armR, false, RunWave);
        }
    }

    public partial class CompanionDriver
    {
        enum RunPhase { Off, Leaving, Running, Waiting, Away, AtMotel }
        RunPhase roadRun;
        readonly List<Vector3> runPath = new List<Vector3>();
        SpawnContinueC runSegment;
        GameObject runCrate, stopCrate;
        int runIndex, runApproachCount;
        float runTravelSign;
        float runSpeed;
        bool runDriverDoor;
        float runOfferUntil, runProbeAt, runCheckAt, runProgressAt, runWaitAt;
        const float StopDelay = 1.5f, NextStopDistance = 7f;
        const float RunRestSeconds = 20f * 60f;
        float runRestUntil;
        bool startRestWhenSeated;
        float runStoppedSince = -1f, runPlanAfter, runDoorClearBy;
        bool askedAtStop, runCarLeft;
        Vector3 runStopPosition;
        Vector3 runStartCar, runProgress;
        internal bool RunActive => roadRun != RunPhase.Off;
        bool RunOffered => runOfferUntil > Time.time && !RunActive;
        string runHint;
        string runOfferLine;
        internal string RunHint => RunOffered ? runHint : null;
        // The base controller is sized for the uncle in a coat. Use a shoulder-width
        // capsule during this outing, both in the planner and on the moving character.
        internal float RunRadius => Mathf.Min(GetComponent<CharacterController>().radius * Mathf.Abs(transform.lossyScale.x),
            RunHeight * 0.145f);
        float savedRunRadius;
        internal float RunHeight => GetComponent<CharacterController>().height * Mathf.Abs(transform.lossyScale.y);

        internal Vector3 RunExit(UncleLogicC u, out Vector3 across)
        {
            var car = u.carLogic.GetComponent<CarLogicC>();
            across = Flat(u.uncleDoorTrigger.transform.position - car.leftDoor.transform.position).normalized;
            return u.uncleDoorTrigger.transform.position + across * (RunRadius + 1.9f);
        }

        Vector3 runExitStart, runExitDoor;
        float runExitTime;
        const float RunExitDuration = 4f;

        // The seated actor's origin is offset from her visible hips and may already be
        // behind a rail. Guide the animated body through the chosen door before enabling physics.
        void PoseRunExit()
        {
            if (roadRun != RunPhase.Leaving || outState != Out.Exiting || !uHip || runPath.Count < 2) return;
            transform.position += Flat(RunExitHips() - uHip.position);
        }

        Vector3 RunExitHips()
        {
            float t = Mathf.Clamp01((Time.time - runExitTime) / RunExitDuration);
            return t < 0.55f
                ? Vector3.Lerp(runExitStart, runExitDoor, Mathf.SmoothStep(0f, 1f, t / 0.55f))
                : Vector3.Lerp(runExitDoor, runPath[0], Mathf.SmoothStep(0f, 1f, (t - 0.55f) / 0.45f));
        }

        bool WithinRunCall(UncleLogicC u)
        {
            if (PlayerSat()) return true;
            var seat = u.uncleCarTransform.position;
            var player = u.player.transform.position;
            float distance = (player - seat).sqrMagnitude;
            if (distance < 35f * 35f) return true;
            if (distance > 48f * 48f) return false;
            var box = RunOffered && stopCrate ? stopCrate : NearestStopCrate(seat);
            return box && (player - box.transform.position).sqrMagnitude < 8f * 8f;
        }

        bool ReadyForRun(UncleLogicC u, CarLogicC car)
        {
            return u.player && outState == Out.InCar && u.uncleDoorTrigger && u.uncleCarTransform &&
                WithinRunCall(u) &&
                car.playerSeat && car.leftDoor && car.rightDoor && !MornHolding && !fetching && !pouring &&
                ExitBlocked(u, RunOffered && !u.isTalking && remarks != null && remarks.SpeakingText == runOfferLine) == null;
        }

        internal bool PlanParkedRun(UncleLogicC u, RunVerge.Direction direction)
        {
            Vector3 across;
            Vector3 exit = RunExit(u, out across);
            RaycastHit doorGround;
            return RunVerge.Floor(u.uncleDoorTrigger.transform.position, out doorGround) &&
                RunVerge.Build(RouteGeneratorC.Global, exit, across, RunRadius, RunHeight,
                    transform, runPath, out runSegment, doorGround.point, u.carLogic.transform.root,
                    RunDriverExit(u),
                    out runDriverDoor, out runApproachCount, direction);
        }

        Vector3? RunDriverExit(UncleLogicC u)
        {
            var door = u.carLogic.GetComponent<CarLogicC>().leftDoor.GetComponent<DoorLogicC>();
            return !PlayerSat() && door && !door.isLocked && !door.isBroken ? door.transform.position : (Vector3?)null;
        }

        bool PlanRun(UncleLogicC u, RunVerge.Direction direction)
        {
            return (PlayerSat() || !RunVerge.NearServices(u.player.transform.position)) && PlanParkedRun(u, direction);
        }

        internal void RunOfferTick(KeyCode key, bool accept)
        {
            if (!CharFeatures.Has("road_run") || RunActive || gestures == null || !gestures.HasRun) return;
            if (!accept && Time.time < runProbeAt) return;
            runProbeAt = Time.time + 0.5f;
            var u = OutU();
            if (!u || !u.carLogic || !u.uncleCarTransform) { runOfferUntil = 0f; return; }
            var car = u.carLogic.GetComponent<CarLogicC>();
            Vector3 position = u.uncleCarTransform.position;
            if (startRestWhenSeated)
            {
                if (!u.isSat || outState != Out.InCar) return;
                startRestWhenSeated = false;
                runRestUntil = Time.time + RunRestSeconds;
                runStopPosition = position;
                askedAtStop = true;
            }
            if (Flat(position - runStopPosition).sqrMagnitude >= NextStopDistance * NextStopDistance)
            {
                soloRoll = null;
                askedAtStop = false;
                runOfferUntil = runPlanAfter = 0f;
                runStoppedSince = -1f;
                runStopPosition = position;
            }
            if (!car || CarSpeed() >= 0.5f)
            {
                runStoppedSince = -1f;
                runOfferUntil = 0f;
                return;
            }
            if (runStoppedSince < 0f) runStoppedSince = Time.time;
            if (Time.time - runStoppedSince < StopDelay) return;
            if (Time.time < runRestUntil && !RunOffered)
            {
                askedAtStop = true;
                return;
            }
            if (!ReadyForRun(u, car)) { runOfferUntil = 0f; return; }
            if (RunOffered && accept)
            {
                runOfferUntil = 0f;
                if ((offeredSolo && DestinationCountry() <= 0) ||
                    !PlanRun(u, offeredSolo ? RunVerge.Direction.Reverse : RunVerge.Direction.Forward)) return;
                soloCountry = offeredSolo ? DestinationCountry() : 0;
                runCrate = null;
                runIndex = 0;
                runCarLeft = false;
                runTravelSign = Mathf.Sign(runPath[runPath.Count - 1].z - runPath[runApproachCount - 1].z);
                runStartCar = u.uncleCarTransform.position;
                roadRun = RunPhase.Leaving;
                StartCoroutine(ExitCar(u, null));
                return;
            }
            if (askedAtStop || Time.time < runPlanAfter || remarks == null || !remarks.CanSay(u) || !u.director) return;
            if (!soloRoll.HasValue) soloRoll = Random.Range(0, 12) == 0;
            var direction = soloRoll == true && DestinationCountry() > 0 ? RunVerge.Direction.PreferReverse : RunVerge.Direction.Forward;
            if (!PlanRun(u, direction)) { runPlanAfter = Time.time + 4f; return; }
            ShowRunOffer(u, key);
        }

        GameObject NearestStopCrate(Vector3 car)
        {
            var route = RouteGeneratorC.Global;
            if (!route || route.cratesToBeCleanedUp == null) return null;
            GameObject closest = null;
            float nearest = 48f * 48f;
            foreach (var box in route.cratesToBeCleanedUp)
            {
                if (!box || !box.GetComponent<BoxContentsC>()) continue;
                float distance = (box.transform.position - car).sqrMagnitude;
                if (distance >= nearest || !IsLooseCrate(box)) continue;
                closest = box;
                nearest = distance;
            }
            return closest;
        }

        static bool NeedsRoadRepair(CarPerformanceC car)
        {
            if (!car) return false;
            foreach (var part in new[] { car.InstalledEngine, car.installedIgnitionCoil, car.installedCarburettor,
                car.installedBattery, car.frontLeftTyre, car.frontRightTyre, car.rearLeftTyre, car.rearRightTyre })
            {
                if (!part) return true;
                var condition = part.GetComponent<EngineComponentC>();
                if (condition && condition.Condition <= 0f) return true;
            }
            return false;
        }

        bool ShowRunOffer(UncleLogicC u, KeyCode key)
        {
            if (remarks == null || !remarks.CanSay(u) || !u.director) return false;
            offeredSolo = PlannedReverse(u);
            runOfferLine = offeredSolo
                ? GameText.Choose("Mind if I run back along the verge? Go on ahead. I'll meet you at the next motel.",
                    "Можно я пробегусь в обратную сторону? Поезжай дальше, встретимся у мотеля в следующем городе.")
                : GameText.Choose("Could I run ahead? Pick me up along the road.",
                    "Можно я пробегусь вперёд? Подберёшь меня по дороге?");
            StartCoroutine(remarks.Say(u, runOfferLine));
            if (!remarks.Busy) return false;
            runStopPosition = u.uncleCarTransform.position;
            askedAtStop = true;
            stopCrate = NearestStopCrate(runStopPosition);
            bool busyStop = stopCrate || NeedsRoadRepair(u.carLogic.GetComponent<CarPerformanceC>());
            runOfferUntil = Time.time + (busyStop ? 24f : 14f);
            runHint = "[" + key + "] " + GameText.Choose("Let Suzuka go for a run", "Разрешить Сузуке пробежку");
            return true;
        }

        void EndRoadRun()
        {
            if (!RunActive) return;
            soloCountry = 0;
            roadRun = RunPhase.Off;
            startRestWhenSeated = true;
            if (savedRunRadius > 0f)
            {
                GetComponent<CharacterController>().radius = savedRunRadius;
                savedRunRadius = 0f;
            }
            if (gestures != null) { gestures.RunMode = false; gestures.WalkBlend = 0f; }
            if (life != null) life.RunWave = 0f;
            var ai = GetComponent<AIPath>();
            if (ai && !InCar() && !MornHolding && outState != Out.InCar) ai.canMove = true;
            runCrate = stopCrate = null;
            runPath.Clear();
        }

        void RunWait(string reason)
        {
            Debug.Log("[Umamusume companion] Suzuka waits: " + reason + " (point " + runIndex + "/" + runPath.Count + ")");
            if (SoloTrip) { LeaveForMotel(); return; }
            roadRun = RunPhase.Waiting;
            gestures.RunMode = false;
            gestures.WalkBlend = 0f;
            runWaitAt = Time.time;
            outState = Out.Wait;
            if (outT) outT.position = transform.position;
            if (runCrate) OutSay("run_crate");
        }

        void TickRoadRun(UncleLogicC u)
        {
            var ai = GetComponent<AIPath>();
            var cc = GetComponent<CharacterController>();
            if (!runSegment || !RouteGeneratorC.Global || u.restrictTalk || !u.uncleCarTransform || !ai || !cc || !cc.enabled ||
                !CharFeatures.Has("road_run"))
            {
                if (SoloTrip) { LeaveForMotel(); return; }
                EndRoadRun();
                if (u.uncleCarTransform) StartBoarding(u, "run interrupted");
                else WarpIn(u, "road removed");
                return;
            }
            Vector3 car = u.uncleCarTransform.position;
            float distance = Flat(car - transform.position).magnitude;
            if (Flat(car - runStartCar).magnitude > 7f) runCarLeft = true;
            if (runCarLeft && (distance > RunVerge.RunSteps * RunVerge.Step + 100f || (car.z - transform.position.z) *
                runTravelSign > 40f))
            {
                if (SoloTrip) { LeaveForMotel(); return; }
                EndRoadRun();
                WarpIn(u, "drove past the runner");
                return;
            }
            if (!SoloTrip && runCarLeft && distance < 13f && CarSpeed() < 1f)
            {
                StartBoarding(u, "picked up Suzuka");
                return;
            }
            if (roadRun == RunPhase.Leaving)
            {
                ai.canMove = false;
                ai.target = null;
                roadRun = RunPhase.Running;
                gestures.RunMode = true;
                gestures.WalkBlend = 1f;
                runSpeed = 0f;
                runProgress = transform.position;
                runProgressAt = runCheckAt = Time.time;
                runDoorClearBy = Time.time + 1.8f;
            }
            if (roadRun == RunPhase.Waiting)
            {
                cc.SimpleMove(Vector3.zero);
                Vector3 facing = Flat(car - transform.position);
                if (facing.sqrMagnitude > 1f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(facing), 220f * Time.deltaTime);
                if (life != null)
                    life.RunWave = (distance < 65f || Time.time - runWaitAt < 3f) && Mathf.Repeat(Time.time - runWaitAt, 5f) < 2f ? 1f : 0f;
                return;
            }
            Vector3 pos = transform.position;
            while (runIndex < runPath.Count &&
                Flat(runPath[runIndex] - pos).magnitude < (runIndex < runApproachCount ? 0.25f : 0.65f)) runIndex++;
            if (runIndex >= runPath.Count) { RunWait("finished"); return; }
            Vector3 next = runPath[runIndex];
            if (Time.time >= runCheckAt)
            {
                runCheckAt = Time.time + 0.2f;
                var route = RouteGeneratorC.Global;
                if (!SoloTrip && route && route.cratesToBeCleanedUp != null)
                    foreach (var box in route.cratesToBeCleanedUp)
                        if (box && box.GetComponent<BoxContentsC>() && (box.transform.position - pos).sqrMagnitude < 49f &&
                            box != stopCrate &&
                            IsLooseCrate(box)) { runCrate = box; RunWait("roadside crate"); return; }
                RaycastHit ground;
                if (!RunVerge.Floor(pos, out ground) ||
                    !RunVerge.Passage(runSegment, ground.point, next, RunRadius, RunHeight, transform,
                        runIndex >= runApproachCount, allowSurfaceChange: true))
                {
                    // DoorLogic closes the door over several frames. Wait for the handle
                    // to swing clear before taking the first steps.
                    if (runIndex < runApproachCount && Time.time < runDoorClearBy)
                    {
                        runCheckAt = Time.time;
                        runProgressAt = Time.time;
                        cc.SimpleMove(Vector3.zero);
                        return;
                    }
                    RunWait("passage changed");
                    return;
                }
            }
            if (Flat(pos - runProgress).sqrMagnitude > 0.36f)
            { runProgress = pos; runProgressAt = Time.time; }
            else if (Time.time - runProgressAt > 1.5f) { RunWait("blocked while moving"); return; }
            var dir = Flat(next - pos);
            float cruise = Mathf.Max(2f, gestures.WalkNaturalSpeed(true) * LegUnit());
            float target = cruise;
            if (runPath.Count - runIndex <= 5)
            {
                float remaining = dir.magnitude;
                for (int i = runIndex + 1; i < runPath.Count; i++)
                    remaining += Flat(runPath[i] - runPath[i - 1]).magnitude;
                target = Mathf.Min(cruise, Mathf.Sqrt(2f * cruise * remaining));
            }
            runSpeed = Mathf.MoveTowards(runSpeed, target, cruise * Time.deltaTime);
            cc.SimpleMove(dir.normalized * Mathf.Min(runSpeed, dir.magnitude / Mathf.Max(0.001f, Time.deltaTime)));
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), 400f * Time.deltaTime);
        }
    }
}
