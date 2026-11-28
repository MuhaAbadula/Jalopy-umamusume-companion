#if DEBUG
using System.Collections.Generic;
using UnityEngine;

namespace UmamusumeCompanion
{
    public partial class DebugPanel
    {
        static string ToSuzukaRun(bool solo)
        {
            var route = Route();
            var root = CarRoot();
            var car = Car();
            var u = Uncle();
            var driver = u ? u.GetComponent<CompanionDriver>() : null;
            if (!route || !car || !root || !driver || !CharFeatures.Has("road_run") || !u.isSat || driver.Outside)
                return GameText.Choose("Seat Suzuka in the car first.", "Сначала посади Сузуку в машину.");
            if (MainMenuC.Global.restrictPause || u.restrictTalk)
                return GameText.Choose("Finish the current scene first.", "Сначала закончи текущую сцену.");
            if (solo && CompanionDriver.DestinationCountry() <= 0)
                return GameText.Choose("Choose a route ending in a town with a motel.", "Выбери маршрут до города с мотелем.");
            var direction = solo ? RunVerge.Direction.Reverse : RunVerge.Direction.Forward;
            var body = root.GetComponent<Rigidbody>();
            if (!body || !car.leftDoor || !car.rightDoor || !car.playerSeat || !u.uncleDoorTrigger || !u.uncleCarTransform) return "Car unavailable.";
            var seat = car.playerSeat.transform;
            var seatLogic = seat.GetComponent<SeatLogicC>();
            bool sat = PlayerSat();
            if (!sat && (!seatLogic || !seatLogic.doorExit)) return GameText.Choose("Driver's door unavailable.", "Не найдена водительская дверь.");
            string blocked = driver.DebugRunBlocked(u);
            if (blocked != null) return blocked;
            var wheels = root.GetComponentsInChildren<WheelCollider>();
            if (wheels.Length < 4) return GameText.Choose("Car wheels unavailable.", "Не найдены колёса машины.");
            Vector3 across;
            var exit = driver.RunExit(u, out across);
            float radius = driver.RunRadius;
            float height = driver.RunHeight;
            float side = route.drivingTowardsHome ? 1f : -1f;
            var turn = Quaternion.AngleAxis(Vector3.SignedAngle(across, Vector3.right * side, Vector3.up), Vector3.up);
            var rotation = Quaternion.Euler(0f, (turn * root.rotation).eulerAngles.y, 0f);
            var align = rotation * Quaternion.Inverse(root.rotation);
            var path = new List<Vector3>();
            var originalPosition = root.position;
            var originalRotation = root.rotation;
            foreach (var obj in route.spawnedRouteSegments)
            {
                var segment = obj ? obj.GetComponent<SpawnContinueC>() : null;
                if (!RunVerge.Ordinary(route, segment) || segment.puddleTargets == null) continue;
                int stride = Mathf.Max(1, segment.puddleTargets.Length / 40);
                for (int i = 0; i < segment.puddleTargets.Length; i += stride)
                {
                    var sample = segment.puddleTargets[i];
                    if (!sample) continue;
                    var p = sample.position;
                    for (int x = 0; x < 50; x += 2)
                    {
                        RaycastHit ground;
                        var seatGoal = p + Vector3.right * (side * x);
                        if (!RoadUnder(segment, seatGoal, out ground) || ground.normal.y < 0.97f) continue;
                        seatGoal.y = ground.point.y + 2.3f;
                        var target = seatGoal + align * (exit - seat.position);
                        Vector3 middle = seatGoal + align * ((u.uncleCarTransform.position - seat.position) * 0.5f);
                        middle.y = seatGoal.y;
                        if (!ParkingClear(segment, middle) || !ConnectedRoad(segment, p, seatGoal)) continue;
                        bool onRoad = true;
                        foreach (var wheel in wheels)
                        {
                            var at = seatGoal + align * (wheel.transform.TransformPoint(wheel.center) - seat.position);
                            if (!RoadUnder(segment, at, out ground)) { onRoad = false; break; }
                        }
                        if (!onRoad) continue;
                        Vector3 playerGoal = seatGoal;
                        if (!sat)
                        {
                            playerGoal += align * (seatLogic.doorExit.transform.position - seat.position);
                            if (!ConnectedRoad(segment, seatGoal, playerGoal)) continue;
                        }
                        SpawnContinueC found;
                        var door = seatGoal + align * (u.uncleDoorTrigger.transform.position - seat.position);
                        RaycastHit doorGround;
                        bool driverDoor;
                        int approach;
                        if (!RunVerge.Floor(door, out doorGround) ||
                            !RunVerge.Build(route, target, Vector3.right * side, radius, height, driver.transform, path, out found, doorGround.point, null, null, out driverDoor, out approach, direction) ||
                            found != segment) continue;
                        var actor = seatGoal + align * (u.uncleCarTransform.position - seat.position);
                        if (Physics.CheckSphere(actor + Vector3.up * 0.6f, 1.5f, ~((1 << 14) | (1 << 17)),
                            QueryTriggerInteraction.Ignore)) continue;
                        Vector3 position = seatGoal + align * (root.position - seat.position);
                        bool keep = false;
                        try
                        {
                            SetCarPose(body, root, position, rotation);
                            keep = driver.PlanParkedRun(u, direction);
                        }
                        finally
                        {
                            if (!keep) SetCarPose(body, root, originalPosition, originalRotation);
                        }
                        if (!keep) continue;
                        if (car.handBrakeObj) car.handBrakeObj.SendMessage("ApplyHandBrake");
                        body.velocity = Vector3.zero;
                        body.angularVelocity = Vector3.zero;
                        if (!sat) PlacePlayer(playerGoal + Vector3.up * 0.15f, rotation.eulerAngles.y);
                        return driver.DebugAskForRun(u);
                    }
                }
            }
            if (solo) return GameText.Choose("No clear reverse run on the loaded road. Drive on and retry.",
                "На загруженном участке нет места для забега назад. Проедь дальше и повтори тест.");
            return GameText.Choose("No clear run from the road. Choose a route on the map or try another leg.",
                "На этом маршруте нет свободного места для пробежки. Выбери другой перегон на карте.");
        }

        // A segment can have road colliders on both sides of a barrier.
        static bool ConnectedRoad(SpawnContinueC segment, Vector3 from, Vector3 to)
        {
            RaycastHit hit;
            if (!RoadUnder(segment, from, out hit)) return false;
            var prev = hit.point + Vector3.up;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / 2f));
            for (int i = 1; i <= steps; i++)
            {
                if (!RoadUnder(segment, Vector3.Lerp(from, to, (float)i / steps), out hit)) return false;
                var next = hit.point + Vector3.up;
                if (Physics.Linecast(prev, next, ~0, QueryTriggerInteraction.Ignore)) return false;
                prev = next;
            }
            return true;
        }

        static bool RoadUnder(SpawnContinueC segment, Vector3 at, out RaycastHit hit)
        {
            return RunVerge.Floor(at, out hit) && hit.collider.gameObject.layer == 14 &&
                hit.collider.GetComponentInParent<SpawnContinueC>() == segment;
        }

        static void SetCarPose(Rigidbody body, Transform root, Vector3 position, Quaternion rotation)
        {
            root.position = position;
            root.rotation = rotation;
            body.position = position;
            body.rotation = rotation;
            Physics.SyncTransforms();
        }

        static bool ParkingClear(SpawnContinueC segment, Vector3 middle)
        {
            foreach (float x in new[] { -2.3f, 2.3f })
                foreach (float z in new[] { -4.5f, 4.5f })
                {
                    RaycastHit h;
                    if (!RoadUnder(segment, middle + new Vector3(x, 0f, z), out h) || h.normal.y < 0.97f ||
                        Mathf.Abs(middle.y - 2.3f - h.point.y) > 0.65f) return false;
                }
            return !Physics.CheckBox(middle + Vector3.up * 0.4f, new Vector3(2.7f, 1.65f, 5.3f),
                Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
        }
    }

    public partial class CompanionDriver
    {
        internal string DebugRunBlocked(UncleLogicC u)
        {
            if (gestures == null || !gestures.HasRun)
                return GameText.Choose("Suzuka's running animation is missing.", "Не загружена анимация бега Сузуки.");
            if (RunActive || RunOffered)
                return GameText.Choose("A run is already in progress or awaiting an answer.", "Сузука уже ждёт ответа или вышла на пробежку.");
            string reason = ExitBlocked(u);
            if (reason != null || MornHolding || fetching || pouring || remarks == null || !remarks.CanSay(u) || !u.director)
                return GameText.Choose("Suzuka is busy. Try again after the scene or dialogue.", "Сузука занята. Дождись конца сцены или реплики и повтори.");
            return null;
        }

        internal string DebugAskForRun(UncleLogicC u)
        {
            runStoppedSince = Time.time - StopDelay;
            runProbeAt = runPlanAfter = 0f;
            return ShowRunOffer(u, CompanionMod.Current.GetPrimaryKeybind("AcceptRun"))
                ? GameText.Choose("Parked on the road. Suzuka is asking to go for a run.", "Машина на дороге. Сузука просит разрешения пробежаться.")
                : GameText.Choose("Parked on the road. The dialogue is busy.", "Машина на дороге. Диалоговое окно занято.");
        }
    }
}
#endif
