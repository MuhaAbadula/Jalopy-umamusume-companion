using System.Collections.Generic;
using UnityEngine;

namespace UmamusumeCompanion
{
    // Jalopy sends Trigger to the first Interactor under the mouse on its normal use click.
    public sealed class LapCargoTarget : MonoBehaviour
    {
        internal CompanionDriver Owner;
        void Trigger()
        {
            if (Owner && CompanionMod.LapInputAllowed) Owner.ClickLapTarget();
        }
    }

    public sealed partial class CompanionMod
    {
        internal static bool LapInputAllowed => active == null && Playing();
    }

    public partial class CompanionDriver
    {
        const int ShopBasket = 210;
        enum LapAction { None, Give, Pack, Take }
        ObjectPickupC lapItem;
        InventoryRelayC lapSlot;
        readonly Dictionary<Collider, bool> lapColliders = new Dictionary<Collider, bool>();
        Bounds lapMesh;
        BoxCollider lapTarget;
        LapAction lapTargetAction;
        GameObject lapOfferHandledFor;
        bool lapRestored, lapLoadFailed, lapReaching;
        float lapLean, lapGlanceAt, lapReachWeight;
        internal string LapHint { get; private set; }
        internal bool HasLapCargo => lapItem != null;
        internal InventoryLogicC LapBasket => lapItem && lapItem.objectID == ShopBasket
            ? lapItem.GetComponentInChildren<InventoryLogicC>(true) : null;

        static bool Portable(ObjectPickupC item)
        {
            if (!item || !item.isPurchased || item.locked || item.connectedTo || item.isInShoppingKart ||
                item.isInEngine || item.isInGateLock || !InLapCatalogue(item)) return false;
            if (item.objectID == ShopBasket) return true;
            var box = item.GetComponent<BoxContentsC>();
            if (box)
            {
                if (!item.GetComponent<BoxCollider>() || box.GetComponent<Animator>().GetBool("Open")) return false;
                foreach (var slot in box.slots)
                    if (slot && slot.childCount > 0 && !InLapCatalogue(slot.GetChild(0).GetComponent<ObjectPickupC>())) return false;
                return true;
            }
            if (item.GetComponent<EngineComponentC>())
                return item.dimensionX <= 4 && item.dimensionY <= 2 && item.dimensionZ <= 3;
            return item.dimensionX > 0 && item.dimensionX <= 3 && item.dimensionY > 0 && item.dimensionY <= 2 &&
                item.dimensionZ > 0 && item.dimensionZ <= 3 && item.rigidMass <= 12f;
        }

        static bool InLapCatalogue(ObjectPickupC item)
        {
            var menu = MainMenuC.Global;
            if (!item || !menu || item.objectID < 0 || item.objectID >= menu.objectIDCatalogue.Length) return false;
            var prefab = menu.objectIDCatalogue[item.objectID];
            // Quest and mod objects may leave the catalogue ID at its default.
            return prefab && (prefab.name == item.name.Replace("(Clone)", "").Trim() ||
                !string.IsNullOrEmpty(item.engineString) && prefab.GetComponent<ObjectPickupC>().engineString == item.engineString);
        }

        LapAction AtPassengerDoor(DragRigidbodyC drag, out InventoryRelayC room)
        {
            room = null;
            var u = OutU();
            if (!lapRestored || !drag || drag.tweenTransition || drag.pickingUp || drag.droppingOff || !u || !u.player ||
                !u.carLogic || !u.uncleCarTransform || !u.uncleDoorTrigger || PlayerSat() || CarSpeed() >= 0.5f) return LapAction.None;
            var door = u.uncleDoorTrigger.GetComponent<DoorLogicC>();
            if (!door || !door.open || (u.player.transform.position - door.transform.position).sqrMagnitude > 36f) return LapAction.None;
            var car = u.carLogic.GetComponent<CarLogicC>();
            if (!car || !car.leftDoor) return LapAction.None;
            var side = Flat(door.transform.position - car.leftDoor.transform.position);
            var betweenDoors = (door.transform.position + car.leftDoor.transform.position) * 0.5f;
            if (Vector3.Dot(Flat(u.player.transform.position - betweenDoors), side) < 0f) return LapAction.None;
            var held = drag.isHolding1 ? drag.isHolding1.GetComponent<ObjectPickupC>() : null;
            if (!held) return lapItem ? LapAction.Take : LapAction.None;
            if (!CharFeatures.Has("lap_cargo") || !u.isSat || !InCar() || outState != Out.InCar ||
                held.transform.parent != drag.holdingParent1 || held.isTweenTransition || !Portable(held)) return LapAction.None;
            if (!lapItem)
            {
                if (held.objectID == ShopBasket)
                    foreach (var child in held.GetComponentsInChildren<ObjectPickupC>(true))
                        if (child != held && (!Portable(child) || child.objectID == ShopBasket ||
                            child.GetComponent<BoxContentsC>() || !child.inventoryPlacedAt))
                            return LapAction.None;
                return LapAction.Give;
            }
            var basket = LapBasket;
            if (!basket || held.objectID == ShopBasket || held.GetComponent<BoxContentsC>()) return LapAction.None;
            room = FindSlot(basket, held);
            return room ? LapAction.Pack : LapAction.None;
        }

        internal void UpdateLapPrompt(bool playing)
        {
            LapHint = null;
            var drag = playing && Camera.main ? Camera.main.GetComponent<DragRigidbodyC>() : null;
            if (drag && lapOfferHandledFor && drag.isHolding1 != lapOfferHandledFor && drag.isHolding2 != lapOfferHandledFor)
                lapOfferHandledFor = null;
            InventoryRelayC room;
            var action = AtPassengerDoor(drag, out room);
            lapReaching = false;
            if (action == LapAction.None || (action == LapAction.Give && (life == null || legL == null || legR == null)))
            {
                if (lapTarget) lapTarget.enabled = false;
                return;
            }
            SetLapTarget(action);
            RaycastHit hit;
            var ray = Camera.main.ScreenPointToRay(Input.mousePosition);
            if (!UnityEngine.Physics.Raycast(ray, out hit, drag.maxRayDistance, drag.myLayerMask) || hit.collider != lapTarget) return;
            lapReaching = action == LapAction.Give;
            string hint = action == LapAction.Take ? GameText.Choose("Take the item", "Забрать вещь") :
                action == LapAction.Pack ? GameText.Choose("Put in the basket", "Положить в ящик") :
                GameText.Choose("Give to Spe", "Передать Спэ");
            LapHint = hint;
            if (action == LapAction.Give && drag.isHolding1 != lapOfferHandledFor && remarks != null && remarks.CanSay(OutU()))
            {
                StartCoroutine(remarks.Say(OutU(), GameText.Choose("Here, let me hold that!", "Давай сюда, я подержу!")));
                lapOfferHandledFor = drag.isHolding1;
            }
        }

        void SetLapTarget(LapAction action)
        {
            if (!lapTarget)
            {
                var target = new GameObject("Spe passenger handoff");
                target.tag = "Interactor";
                target.layer = OutU().uncleDoorTrigger.layer;
                target.AddComponent<LapCargoTarget>().Owner = this;
                lapTarget = target.AddComponent<BoxCollider>();
                lapTarget.isTrigger = true;
            }
            var t = lapTarget.transform;
            if (action == LapAction.Give)
            {
                var seat = OutU().uncleCarTransform;
                t.SetParent(seat, false);
                Vector3 forward, up;
                life.Facing(out forward, out up);
                var knees = (legR.Knee.position + legL.Knee.position) * 0.5f;
                var hips = (legR.Thigh.position + legL.Thigh.position) * 0.5f;
                float length = Vector3.Distance(hips, knees);
                t.position = Vector3.Lerp(hips, knees, 0.45f) + up * length * 0.65f;
                t.rotation = Quaternion.LookRotation(forward, up);
                float scale = length / t.lossyScale.y;
                var reach = new Bounds(Vector3.zero, new Vector3(1.1f, 1.35f, 1.15f) * scale);
                Transform head;
                if (boneByName.TryGetValue("Head", out head))
                {
                    var face = new Bounds(t.InverseTransformPoint(head.position),
                        new Vector3(1.05f, 0.8f, 0.8f) * scale);
                    reach.Encapsulate(face);
                }
                lapTarget.center = reach.center;
                lapTarget.size = reach.size;
            }
            else
            {
                // PlaceOnLap centres the cargo horizontally and rests its lowest point on the anchor.
                t.SetParent(lapSlot.transform, false);
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.identity;
                lapTarget.center = Vector3.up * lapMesh.extents.y;
                lapTarget.size = lapMesh.size;
            }
            lapTargetAction = action;
            lapTarget.enabled = true;
        }

        internal void ClickLapTarget()
        {
            if (!lapTarget || !lapTarget.enabled) return;
            var drag = DragRigidbodyC.Global;
            InventoryRelayC room;
            var action = AtPassengerDoor(drag, out room);
            if (action != lapTargetAction || action == LapAction.None) return;
            if (action == LapAction.Take)
            {
                foreach (var pair in lapColliders) if (pair.Key) pair.Key.enabled = pair.Value;
                lapItem.gameObject.SendMessage("PickUp");
                if (drag.isHolding1 != lapItem.gameObject) { SecureLapColliders(lapItem); return; }
                // The cursor can still be over Spe when pickup finishes. This is the item she just returned.
                lapOfferHandledFor = lapItem.gameObject;
                lapColliders.Clear();
                lapItem = null;
            }
            else
            {
                var item = drag.isHolding1.GetComponent<ObjectPickupC>();
                item.NoLongerHolding();
                if (action == LapAction.Pack)
                {
                    item.transform.SetParent(room.transform, true);
                    StoreGoods(item, room, LapBasket);
                    SecureLapColliders(item);
                }
                else PlaceOnLap(item);
                drag.isHolding1 = null;
                if (drag.isHolding2) drag.Holding2ToHands();
            }
            LapHint = null;
            lapTarget.enabled = false;
        }

        void SecureLapColliders(ObjectPickupC item)
        {
            foreach (var col in item.GetComponentsInChildren<Collider>(true))
            {
                if (!lapColliders.ContainsKey(col)) lapColliders.Add(col, col.enabled);
                col.enabled = false;
            }
        }

        void PlaceOnLap(ObjectPickupC item)
        {
            var u = OutU();
            var car = u.carLogic.GetComponent<CarLogicC>();
            if (!lapSlot)
            {
                var anchor = new GameObject("Passenger lap");
                anchor.transform.SetParent(u.uncleCarTransform, false);
                lapSlot = anchor.AddComponent<InventoryRelayC>();
                lapSlot.inventoryBase = car.bootInventory;
            }
            lapItem = item;
            // The native hand can enlarge engine parts for inspection. Use the world prefab scale on the seat.
            var engine = item.GetComponent<EngineComponentC>();
            if (engine)
            {
                item.transform.SetParent(null, true);
                item.transform.localScale = MainMenuC.Global.objectIDCatalogue[item.objectID].transform.localScale;
            }
            item.transform.SetParent(lapSlot.transform, true);
            item.transform.localPosition = Vector3.zero;
            item.transform.localEulerAngles = item.inventoryAdjustRotation;
            var boxCollider = item.GetComponent<BoxCollider>();
            if (item.GetComponent<BoxContentsC>()) item.transform.localRotation = Quaternion.identity;
            else if (engine && boxCollider)
            {
                // Rest the broad face on her thighs, with the longest edge across the seat.
                Vector3 size = boxCollider.size;
                Vector3 upAxis = size.z <= size.x && size.z <= size.y ? Vector3.forward :
                    size.y <= size.x ? Vector3.up : Vector3.right;
                Vector3 wideAxis = size.x >= size.y && size.x >= size.z ? Vector3.right :
                    size.z >= size.y ? Vector3.forward : Vector3.up;
                if (wideAxis == upAxis) wideAxis = upAxis == Vector3.right ? Vector3.forward : Vector3.right;
                item.transform.localRotation = Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(wideAxis, upAxis), upAxis));
            }
            var basket = LapBasket;
            if (basket)
            {
                foreach (var cell in basket.inventorySlots)
                {
                    var above = cell.GetComponent<InventoryRelayC>().spaceAbove;
                    if (!above) continue;
                    var vertical = lapSlot.transform.InverseTransformDirection(above.transform.position - cell.position);
                    item.transform.localRotation = Quaternion.FromToRotation(vertical, Vector3.up) * item.transform.localRotation;
                    break;
                }
            }
            item.inventoryPlacedAt = lapSlot.transform;
            lapSlot.isOccupied = true;
            foreach (var child in item.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = LayerMask.NameToLayer("Default");
            var body = item.GetComponent<Rigidbody>();
            if (body) Destroy(body);
            item.SendMessage("IntoInventory");
            SecureLapColliders(item);
            car.bootInventory.SendMessage("ModifyWeight", item.transform);
            // Pickup colliders follow the body of a part or closed crate, including pivot offsets.
            // Animated lids, glow meshes and lock graphics are unsuitable contact surfaces.
            var shape = boxCollider ? new Bounds(boxCollider.center, boxCollider.size) : new Bounds(Vector3.zero, Vector3.one * 0.25f);
            foreach (var wall in item.GetComponents<BoxCollider>()) shape.Encapsulate(new Bounds(wall.center, wall.size));
            for (int i = 0; i < 8; i++)
            {
                var corner = shape.center + Vector3.Scale(shape.extents, new Vector3((i & 1) == 0 ? -1 : 1,
                    (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var point = lapSlot.transform.InverseTransformPoint(item.transform.TransformPoint(corner));
                if (i == 0) lapMesh = new Bounds(point, Vector3.zero);
                else lapMesh.Encapsulate(point);
            }
            item.transform.localPosition -= new Vector3(lapMesh.center.x, lapMesh.min.y, lapMesh.center.z);
            PoseLapCargo(InCar());
        }

        void PoseLapCargo(bool seated)
        {
            if ((!lapItem && !lapReaching && lapReachWeight <= 0f) || !seated || life == null || legL == null || legR == null) return;
            Vector3 forward, up;
            life.Facing(out forward, out up);
            Vector3 side = Vector3.Cross(up, forward).normalized;
            var knee = (legL.Knee.position + legR.Knee.position) * 0.5f;
            var thigh = (legL.Thigh.position + legR.Thigh.position) * 0.5f;
            float length = Vector3.Distance(thigh, knee);
            lapReachWeight = Mathf.MoveTowards(lapReachWeight, lapReaching && !lapItem ? 1f : 0f, Time.deltaTime * 3f);
            if (!lapItem)
            {
                var reach = knee + length * (0.4f * up + 0.12f * forward);
                life.CrateHands(reach - side * length * 0.35f, reach + side * length * 0.35f,
                    side, forward, lapReachWeight);
                return;
            }
            var body = lapSlot.GetComponentInParent<Rigidbody>();
            float turn = body ? Mathf.Clamp(Vector3.Dot(body.angularVelocity, up), -1f, 1f) : 0f;
            lapLean = Mathf.MoveTowards(lapLean, turn, 3f * Time.deltaTime);
            var anchor = lapSlot.transform;
            anchor.rotation = Quaternion.AngleAxis(lapLean * 5f, forward) * Quaternion.LookRotation(forward, up);
            anchor.position = Vector3.Lerp(thigh, knee, 0.63f) + length * (0.23f * up - 0.10f * lapLean * side);
            float width = Mathf.Clamp(anchor.TransformVector(Vector3.right * lapMesh.extents.x).magnitude, length * 0.13f, length * 0.85f);
            var grip = anchor.position + up * Mathf.Min(length * 0.30f, anchor.TransformVector(Vector3.up * lapMesh.extents.y).magnitude);
            life.CrateHands(grip - side * width, grip + side * width, side, forward, 1f);
            if (Mathf.Abs(turn) > 0.48f && Time.time >= lapGlanceAt)
            {
                life.CatchLapCargo();
                lapGlanceAt = Time.time + 7f;
            }
        }
    }

    public sealed partial class Life
    {
        internal void CatchLapCargo() { Attend(Look.Player, 1.3f, 0.85f); }
    }
}
