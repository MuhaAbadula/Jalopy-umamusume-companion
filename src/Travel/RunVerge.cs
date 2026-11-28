using System.Collections.Generic;
using UnityEngine;

namespace UmamusumeCompanion
{
    // A run stays on one ordinary route segment. Stop-offs, junctions, hubs and border
    // prefabs have their own libraries. Some ordinary country roads have zero traffic nodes.
    internal static class RunVerge
    {
        const int Road = 14, Grass = 17;
        const int FloorMask = (1 << Road) | (1 << Grass);
        internal const float Step = 3f;
        internal const int MinSteps = 12, MaxSteps = 44;
        internal const int RunSteps = 160;
        const float MinRunDistance = 120f;

        static readonly float[] Leads = { 0f, 3f, 6f, 9f, 12f, 15f };
        // The Laika's door triggers sit on the front hinges. Cross beside the seat,
        // then stand behind the trailing edge, outside the sweep of the closing leaf.
        internal static Vector3 DoorOpening(Vector3 hinge, Vector3 across)
        {
            return hinge - Vector3.Cross(across, Vector3.up) * 2.2f;
        }
        static readonly float[] DoorOffsets = { 2f, 2.6f, 3.2f };
        static readonly float[] DoorClearances = { 1.9f, 1f, 0.45f, 0f, -0.2f };

        static bool InLibrary(GameObject[] library, string name)
        {
            if (library != null)
                foreach (var prefab in library)
                    if (prefab != null && prefab.name == name) return true;
            return false;
        }

        internal static bool Ordinary(RouteGeneratorC route, SpawnContinueC segment)
        {
            if (!route || !segment || segment.stopOffTarget ||
                !route.spawnedRouteSegments.Contains(segment.gameObject)) return false;
            string name = segment.name.Replace("(Clone)", "").TrimEnd();
            return InLibrary(route.segmentLibraryGer2, name) || InLibrary(route.segmentLibraryGer3, name) ||
                InLibrary(route.segmentLibraryCSFR0, name) || InLibrary(route.segmentLibraryCSFR1, name) ||
                InLibrary(route.segmentLibraryHUN0, name) || InLibrary(route.segmentLibraryHUN2, name) ||
                InLibrary(route.segmentLibraryYUGO0, name) || InLibrary(route.segmentLibraryYUGO1, name) ||
                InLibrary(route.segmentLibraryBUL0, name) || InLibrary(route.segmentLibraryTURK1, name) ||
                InLibrary(route.segmentLibraryTURK2, name);
        }

        internal static bool Floor(Vector3 near, out RaycastHit hit)
        {
            return Physics.Raycast(near + Vector3.up * 4f, Vector3.down, out hit, 11f,
                FloorMask, QueryTriggerInteraction.Ignore) && hit.normal.y >= 0.84f;
        }

        // A separate fuel station or shop can extend over an otherwise ordinary road mesh.
        internal static bool NearServices(Vector3 point)
        {
            foreach (var col in Physics.OverlapSphere(point, 25f, ~0, QueryTriggerInteraction.Collide))
            {
                if (col.GetComponentInParent<StoreC>() || col.GetComponentInParent<ShopC>() ||
                    col.GetComponentInParent<MotelLogicC>() || col.GetComponentInParent<BorderLogicC>() ||
                    col.GetComponentInParent<Hub_CitySpawnC>()) return true;
            }
            return false;
        }

        static bool Sample(SpawnContinueC segment, Vector3 point, out RaycastHit hit)
        {
            return Floor(point, out hit) && hit.collider.GetComponentInParent<SpawnContinueC>() == segment;
        }

        // Find the transition from carriageway to verge on this cross-section. Follow that
        // transition around bends instead of extending the vehicle's forward vector.
        static bool Shoulder(SpawnContinueC segment, Vector3 seed, float side, float radius, out Vector3 point)
        {
            point = seed;
            RaycastHit hit;
            if (!Sample(segment, seed, out hit)) return false;
            int first = hit.collider.gameObject.layer;
            Vector3 across = Vector3.right * (first == Road ? side : -side);
            for (int i = 1; i <= 14; i++)
            {
                Vector3 probe = seed + across * i;
                if (!Sample(segment, probe, out hit)) return false;
                if (hit.collider.gameObject.layer == first) continue;
                probe.x += side * (radius + 1.8f);
                if (!Sample(segment, probe, out hit) || hit.collider.gameObject.layer != Grass) return false;
                point = hit.point;
                return true;
            }
            return false;
        }

        internal static bool Passage(SpawnContinueC segment, Vector3 from, Vector3 to,
            float radius, float height, Transform runner, bool stayOnSurface, Transform parkedCar = null, bool allowSurfaceChange = false)
        {
            Vector3 delta = to - from;
            float horizontal = new Vector2(delta.x, delta.z).magnitude;
            if (horizontal > 16f || Mathf.Abs(delta.y) > 0.5f + horizontal * 0.50f) return false;
            int count = Mathf.Max(1, Mathf.CeilToInt(horizontal));
            Vector3 prev = from;
            var lateral = horizontal > 0.01f ? new Vector3(delta.z, 0f, -delta.x) / horizontal : Vector3.right;
            RaycastHit origin;
            if (!Sample(segment, from, out origin)) return false;
            int surface = origin.collider.gameObject.layer;
            for (int i = 1; i <= count; i++)
            {
                RaycastHit hit;
                if (!Sample(segment, Vector3.Lerp(from, to, (float)i / count), out hit) ||
                    (stayOnSurface && !allowSurfaceChange && hit.collider.gameObject.layer != surface) ||
                    Mathf.Abs(hit.point.y - prev.y) > 0.65f) return false;
                if (stayOnSurface)
                {
                    RaycastHit left, right;
                    if (!Sample(segment, hit.point - lateral * radius, out left) ||
                        !Sample(segment, hit.point + lateral * radius, out right) ||
                        (!allowSurfaceChange && (left.collider.gameObject.layer != surface || right.collider.gameObject.layer != surface)) ||
                        Mathf.Abs(left.point.y - right.point.y) > radius) return false;
                }
                prev = hit.point;
            }
            var low = Vector3.up * (radius + 0.35f);
            var high = Vector3.up * Mathf.Max(radius + 0.35f, height - radius);
            foreach (var col in Physics.OverlapCapsule(to + low, to + high, radius, ~0, QueryTriggerInteraction.Ignore))
                if ((runner == null || !col.transform.IsChildOf(runner)) &&
                    (parkedCar == null || !col.transform.IsChildOf(parkedCar))) return false;
            foreach (var h in Physics.CapsuleCastAll(from + low, from + high, radius,
                delta.normalized, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if ((runner == null || !h.collider.transform.IsChildOf(runner)) &&
                    (parkedCar == null || !h.collider.transform.IsChildOf(parkedCar))) return false;
            return true;
        }

        internal enum Direction { Forward, PreferReverse, Reverse }

        internal static bool Build(RouteGeneratorC route, Vector3 exit, Vector3 across, float radius,
            float height, Transform runner, List<Vector3> path, out SpawnContinueC segment,
            Vector3 door, Transform parkedCar, Vector3? driverDoor, out bool useDriverDoor, out int approachCount, Direction direction = Direction.Forward)
        {
            path.Clear();
            useDriverDoor = false;
            approachCount = 0;
            RaycastHit ground;
            segment = Floor(door, out ground) ? ground.collider.GetComponentInParent<SpawnContinueC>() : null;
            if (!Ordinary(route, segment) || NearServices(door) || across.sqrMagnitude < 0.9f) return false;
            // Stay on the reachable verge. Reversing travel must not reverse which
            // edge of the carriageway we follow on bends.
            if (direction != Direction.Forward && DirectionPath(route, segment, exit, door, driverDoor, across, radius, height,
                runner, parkedCar, -1, path, out useDriverDoor, out approachCount) >= MinRunDistance) return true;
            path.Clear();
            if (direction != Direction.Reverse && DirectionPath(route, segment, exit, door, driverDoor, across, radius, height,
                runner, parkedCar, 1, path, out useDriverDoor, out approachCount) >= MinRunDistance) return true;
            path.Clear();
            return false;
        }

        static float DirectionPath(RouteGeneratorC route, SpawnContinueC segment, Vector3 exit, Vector3 door,
            Vector3? driverDoor, Vector3 across, float radius, float height, Transform runner, Transform parkedCar,
            int direction, List<Vector3> path, out bool useDriverDoor, out int approachCount)
        {
            useDriverDoor = false;
            approachCount = 0;
            RaycastHit ground;
            var forward = Vector3.Cross(across, Vector3.up).normalized * direction;
            float roadSign = route.drivingTowardsHome ? 1f : -1f;
            // Keep the wide grass route where the car already stands on the verge.
            if (across.x * roadSign > 0.35f && Sample(segment, exit, out ground) &&
                GrassPath(segment, ground.point, roadSign, direction, radius, height, runner, path) &&
                ConnectExit(segment, path, door, driverDoor, across, radius, height, runner, parkedCar,
                    out useDriverDoor, out approachCount))
            {
                var heading = Vector3.ProjectOnPlane(path[path.Count - 1] - path[path.Count - 2], Vector3.up).normalized;
                return FinishPath(segment, radius, height, runner, direction, path, heading, approachCount);
            }

            foreach (float lead in Leads)
            {
                path.Clear();
                if (!Sample(segment, door + forward * lead, out ground)) continue;
                Vector3 first;
                if (!EdgePoint(segment, ground.point, across, radius, out first) ||
                    Vector3.Dot(first - door, across) < -radius ||
                    !Passage(segment, first, first, radius, height, runner, false)) continue;
                path.Add(first);
                var heading = forward;
                while (path.Count < 7 && ExtendEdge(segment, radius, height, runner, path, ref heading, direction)) { }
                if (path.Count == 7 && ConnectExit(segment, path, door, driverDoor, across, radius, height,
                    runner, parkedCar, out useDriverDoor, out approachCount))
                    return FinishPath(segment, radius, height, runner, direction, path, heading, approachCount);
            }
            path.Clear();
            return 0f;
        }

        static float FinishPath(SpawnContinueC segment, float radius, float height, Transform runner, int direction,
            List<Vector3> path, Vector3 heading, int approachCount)
        {
            // Score only running distance. A longer detour around the parked car is no advantage.
            float length = 0f;
            for (int i = approachCount; i < path.Count; i++)
                length += Vector3.Distance(path[i - 1], path[i]);
            while (length < RunSteps * Step && ExtendEdge(segment, radius, height, runner, path, ref heading, direction))
                length += Vector3.Distance(path[path.Count - 2], path[path.Count - 1]);
            return Mathf.Min(length, RunSteps * Step);
        }

        static bool ExtendEdge(SpawnContinueC segment, float radius, float height, Transform runner,
            List<Vector3> path, ref Vector3 heading, int direction)
        {
            var last = path[path.Count - 1];
            Vector3 next;
            if (!EdgePoint(segment, last + heading * Step, Vector3.Cross(Vector3.up, heading) * direction, radius, out next) ||
                !Passage(segment, last, next, radius, height, runner, true) ||
                (path.Count % 4 == 1 && NearServices(next))) return false;
            var delta = Vector3.ProjectOnPlane(next - last, Vector3.up);
            if (Vector3.Dot(delta, heading) < Step * 0.5f || delta.magnitude > Step * 2f) return false;
            path.Add(next);
            heading = Vector3.RotateTowards(heading, delta.normalized, 0.20f, 0f);
            return true;
        }

        // Only the step out of the cabin can overlap the parked car. Once on foot,
        // every leg must clear the car as well as the fence and roadside objects.
        static bool ConnectExit(SpawnContinueC segment, List<Vector3> path, Vector3 passenger,
            Vector3? driver, Vector3 across, float radius, float height, Transform runner, Transform car,
            out bool useDriverDoor, out int approachCount)
        {
            useDriverDoor = false;
            approachCount = 0;
            var forward = Vector3.Cross(across, Vector3.up);
            var carLogic = car ? car.GetComponentInChildren<CarLogicC>() : null;
            for (int side = 0; side < (driver.HasValue ? 2 : 1); side++)
            {
                var door = DoorOpening(side == 0 ? passenger : driver.Value, across);
                var outward = side == 0 ? across : -across;
                var trigger = carLogic ? (side == 0 ? carLogic.rightDoor : carLogic.leftDoor) : null;
                var leaf = trigger ? trigger.GetComponent<DoorLogicC>() : null;
                // These walking legs are used only after the open door has swung shut.
                Transform openLeaf = leaf && leaf.open ? leaf.transform.parent : null;
                foreach (float back in DoorOffsets)
                foreach (float clearance in DoorClearances)
                {
                    RaycastHit floor;
                    if (!Sample(segment, door, out floor)) continue;
                    var from = floor.point;
                    if (!Sample(segment, from + outward * (radius + clearance) - forward * back, out floor)) continue;
                    var landing = floor.point;
                    if (!Passage(segment, from, landing, radius, height, runner, false, car) ||
                        !Passage(segment, landing, landing, radius, height, runner, false, openLeaf)) continue;
                    if (!Passage(segment, landing, path[0], radius, height, runner, false, openLeaf))
                    {
                        // Keep her on the exit side up to the bumper before turning to the verge.
                        float ahead = Vector3.Dot(path[0] - landing, forward);
                        if (Mathf.Abs(ahead) < Step || !Sample(segment, landing + forward * ahead, out floor) ||
                            !Passage(segment, landing, floor.point, radius, height, runner, false, openLeaf) ||
                            !Passage(segment, floor.point, path[0], radius, height, runner, false, openLeaf)) continue;
                        path.Insert(0, floor.point);
                        approachCount++;
                    }
                    path.Insert(0, landing);
                    approachCount += 2;
                    useDriverDoor = side == 1;
                    return true;
                }
            }
            return false;
        }

        static bool GrassPath(SpawnContinueC segment, Vector3 start, float side, int direction, float radius,
            float height, Transform runner, List<Vector3> path)
        {
            RaycastHit hit;
            Vector3 p;
            if (!Shoulder(segment, start, side, radius, out p)) return false;
            // A car parked on a wide grass verge can be outside the usual running line.
            // Keep her on that side instead of steering her back across the parked car.
            float extra = Mathf.Max((start.x - p.x) * side, 0f) + 1.5f;
            if (!Sample(segment, p + Vector3.right * (side * extra), out hit) ||
                hit.collider.gameObject.layer != Grass) return false;
            p = hit.point;
            if (!Passage(segment, start, p, radius, height, runner, false)) return false;
            path.Add(p);
            float length = Vector3.Distance(start, p);
            for (int i = 0; i < MaxSteps; i++)
            {
                Vector3 next;
                Vector3 seed = p + Vector3.forward * (Step * side * direction) - Vector3.right * (side * extra);
                if (!Shoulder(segment, seed, side, radius, out next)) break;
                next.x += side * extra;
                // Clear the parked car before following a bend back towards the car.
                if (i < 4 && (next.x - path[0].x) * side < 0f) next.x = path[0].x;
                if (!Sample(segment, next, out hit)) break;
                next = hit.point;
                length += Vector3.Distance(p, next);
                if (length > MaxSteps * Step || !Passage(segment, p, next, radius, height, runner, true) ||
                    (i % 4 == 0 && NearServices(next))) break;
                path.Add(next);
                p = next;
            }
            return path.Count > MinSteps;
        }

        static bool EdgePoint(SpawnContinueC segment, Vector3 seed, Vector3 across, float radius, out Vector3 point)
        {
            point = seed;
            RaycastHit floor;
            if (!Sample(segment, seed, out floor)) return false;
            const float reach = 30f;
            bool grass = floor.collider.gameObject.layer == Grass;
            // On grass find the road to the inside. On pavement look outwards, stopping
            // at the near face of any rail even if the grass boundary is further away.
            var direction = grass ? -across : across;
            float boundary = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(floor.point + Vector3.up, direction, reach, ~0,
                QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<SpawnContinueC>() == segment)
                    boundary = Mathf.Min(boundary, hit.distance);
            int layer = floor.collider.gameObject.layer;
            for (int i = 1; i <= reach && i < boundary; i++)
            {
                RaycastHit surface;
                if (!Sample(segment, seed + direction * i, out surface) || surface.collider.gameObject.layer != layer)
                { boundary = i - 0.5f; break; }
            }
            if (boundary > reach) return false;
            point = seed + direction * (boundary - radius - 0.65f);
            if (!Sample(segment, point, out floor) || floor.collider.gameObject.layer != layer) return false;
            point = floor.point;
            return true;
        }
    }
}
