using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace UmamusumeCompanion
{
    internal sealed class LapItemState
    {
        public int id, country, liquid, mix, water, charges, ammo;
        public float condition, fuel, charge;
        public int[] slot;
        public Vector3 localPosition, localAngles;

        internal void Write(BinaryWriter writer)
        {
            writer.Write(id); writer.Write(country); writer.Write(liquid); writer.Write(mix);
            writer.Write(water); writer.Write(charges); writer.Write(ammo);
            writer.Write(condition); writer.Write(fuel); writer.Write(charge);
            writer.Write(slot == null ? 0 : slot.Length);
            if (slot != null) foreach (int part in slot) writer.Write(part);
            writer.Write(localPosition.x); writer.Write(localPosition.y); writer.Write(localPosition.z);
            writer.Write(localAngles.x); writer.Write(localAngles.y); writer.Write(localAngles.z);
        }

        internal static LapItemState Read(BinaryReader reader)
        {
            var s = new LapItemState {
                id = reader.ReadInt32(), country = reader.ReadInt32(), liquid = reader.ReadInt32(), mix = reader.ReadInt32(),
                water = reader.ReadInt32(), charges = reader.ReadInt32(), ammo = reader.ReadInt32(),
                condition = reader.ReadSingle(), fuel = reader.ReadSingle(), charge = reader.ReadSingle()
            };
            int depth = reader.ReadInt32();
            if (depth < 0 || depth > 32) throw new InvalidDataException("Invalid basket slot");
            s.slot = new int[depth];
            for (int i = 0; i < depth; i++) s.slot[i] = reader.ReadInt32();
            s.localPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            s.localAngles = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            return s;
        }

        internal static LapItemState Read(ObjectPickupC item, Transform basket = null)
        {
            var s = new LapItemState { id = item.objectID, country = item.tradeGoodCountryCode };
            if (basket)
            {
                var path = new List<int>();
                for (var t = item.transform.parent; t != basket; t = t.parent) path.Add(t.GetSiblingIndex());
                path.Reverse();
                s.slot = path.ToArray();
                s.localPosition = item.transform.localPosition;
                s.localAngles = item.transform.localEulerAngles;
            }
            var engine = item.GetComponent<EngineComponentC>();
            if (engine)
            {
                s.condition = engine.Condition; s.fuel = engine.currentFuelAmount; s.mix = engine.fuelMix;
                s.water = engine.currentWaterCharges; s.charge = engine.charge;
            }
            var oil = item.GetComponent<OilBottleC>();
            var bottle = item.GetComponent<WaterBottleLogicC>();
            var can = item.GetComponent<PortableFuelC>();
            var kit = item.GetComponent<EngineRepairKitC>();
            if (oil) s.liquid = oil.oilLevel;
            if (bottle) s.liquid = bottle.waterLevel;
            if (can) { s.liquid = can.fuelLevel; s.mix = can.fuelMix; }
            if (kit) { s.charges = kit.kitCharges; s.ammo = kit.repairKitAmmo; }
            return s;
        }

        internal ObjectPickupC Spawn(MainMenuC menu, Transform parent)
        {
            var obj = UnityEngine.Object.Instantiate(menu.objectIDCatalogue[id]);
            obj.transform.SetParent(parent, true);
            var item = obj.GetComponent<ObjectPickupC>();
            item.isPurchased = true;
            if (item.isTradeGood && country >= 0 && country < item.countryMat.Length)
            {
                item.hasBeenTradeUpdated = true;
                item.tradeGoodCountryCode = country;
                item.startMaterial = item.countryMat[country];
                item.LoadRendersFromSave();
            }
            var engine = obj.GetComponent<EngineComponentC>();
            if (engine)
            {
                engine.Condition = condition; engine.currentFuelAmount = fuel; engine.fuelMix = mix;
                engine.currentWaterCharges = water; engine.charge = charge;
            }
            var oil = obj.GetComponent<OilBottleC>();
            var bottle = obj.GetComponent<WaterBottleLogicC>();
            var can = obj.GetComponent<PortableFuelC>();
            var kit = obj.GetComponent<EngineRepairKitC>();
            if (oil) { oil.oilLevel = liquid; oil.OilUpdate(); }
            if (bottle) { bottle.waterLevel = liquid; bottle.WaterUpdate(); }
            if (can) { can.fuelLevel = liquid; can.fuelMix = mix; can.FuelUpdate(); }
            if (kit) { kit.kitCharges = charges; kit.repairKitAmmo = ammo; }
            return item;
        }
    }

    internal sealed class LapCargoState
    {
        public LapItemState item;
        public LapItemState[] contents;
        public int crateKind, crateFlags;

        internal static LapCargoState Read(string path)
        {
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.ReadInt32() != 3) throw new InvalidDataException("Unknown lap cargo version");
                var state = new LapCargoState { item = LapItemState.Read(reader), crateKind = reader.ReadInt32(), crateFlags = reader.ReadInt32() };
                int count = reader.ReadInt32();
                if (count < 0 || count > 128) throw new InvalidDataException("Invalid basket contents");
                state.contents = new LapItemState[count];
                for (int i = 0; i < count; i++) state.contents[i] = LapItemState.Read(reader);
                return state;
            }
        }

        internal void Write(string path)
        {
            using (var writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write(3);
                item.Write(writer);
                writer.Write(crateKind);
                writer.Write(crateFlags);
                writer.Write(contents.Length);
                foreach (var child in contents) child.Write(writer);
            }
        }
    }

    // The game first checkpoints inventory in memory, then writes Save.sfminsk on scene exit.
    // Match those two steps, including stock backups, without changing the native save format.
    internal static class LapCargoSave
    {
        static bool installed, initialized;
        internal static LapCargoState Checkpoint;
        static string SnapshotPath()
        {
            string game = Path.Combine(Path.Combine(Application.persistentDataPath, "Saves"), "Save.sfminsk");
            if (!File.Exists(game)) return null;
            using (var file = File.OpenRead(game))
            using (var hash = SHA256.Create())
                return Path.Combine(Path.Combine(CompanionStorage.SaveDirectory, "lap-cargo"),
                    BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "") + ".lap");
        }
        internal static void EnsureLoaded()
        {
            if (initialized) return;
            string path = SnapshotPath();
            if (path != null && File.Exists(path)) Checkpoint = LapCargoState.Read(path);
            initialized = true;
        }
        internal static void Install()
        {
            if (installed) return;
            var h = new Harmony("jalopy.umamusumecompanion.lapcargo");
            h.Patch(AccessTools.Method(typeof(MainMenuC), "SaveInventory"), postfix: Hook(nameof(Capture)));
            h.Patch(AccessTools.Method(typeof(ES3), "SaveFiles"), prefix: Hook(nameof(BeforeWrite)), postfix: Hook(nameof(AfterWrite)));
            h.Patch(AccessTools.Method(typeof(MainMenuClickersC), "EraseSaveData"), postfix: Hook(nameof(Reset)));
            h.Patch(AccessTools.Method(typeof(BorderLogicC), "PerformBootSearch"), prefix: Hook(nameof(Inspect)));
            installed = true;
        }
        static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(LapCargoSave), name);
        static void Capture()
        {
            var driver = UnityEngine.Object.FindObjectOfType<CompanionDriver>();
            if (driver && driver.LapReady) { Checkpoint = driver.CaptureLap(); initialized = true; }
        }
        static void Reset() { initialized = true; Checkpoint = null; }
        static void BeforeWrite()
        {
            try { EnsureLoaded(); } catch (Exception ex) { Debug.LogException(ex); }
        }
        static void AfterWrite()
        {
            if (!initialized) return;
            try
            {
                string path = SnapshotPath();
                if (path == null) return;
                if (Checkpoint == null) { if (File.Exists(path)) File.Delete(path); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                Checkpoint.Write(path + ".tmp");
                if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
                else File.Move(path + ".tmp", path);
            }
            catch (Exception ex) { Debug.LogException(ex); }
        }
        static void Inspect(BorderLogicC __instance)
        {
            var driver = UnityEngine.Object.FindObjectOfType<CompanionDriver>();
            if (driver) driver.InspectLap(__instance);
        }
    }

    // Restored boxes already have stock. BoxContentsC.Start (also replaced by JaLoader)
    // would roll fresh stock. Its only per-frame work is the out-of-world cleanup.
    // The native opener, pickup callbacks and RemoveContent continue to own interactions.
    internal sealed class RestoredLapCrate : MonoBehaviour
    {
        void Update() { if (transform.position.y < -4000f) Destroy(gameObject); }
    }

    public partial class CompanionDriver
    {
        internal bool LapReady => lapRestored;

        internal LapCargoState CaptureLap()
        {
            if (!lapItem) return null;
            var contents = new List<LapItemState>();
            var box = lapItem.GetComponent<BoxContentsC>();
            if (box)
            {
                foreach (var slot in box.slots)
                    if (slot && slot.childCount > 0)
                        contents.Add(LapItemState.Read(slot.GetChild(0).GetComponent<ObjectPickupC>(), lapItem.transform));
            }
            else if (LapBasket)
                foreach (var item in lapItem.GetComponentsInChildren<ObjectPickupC>(true))
                    if (item != lapItem && item.inventoryPlacedAt && item.transform.parent == item.inventoryPlacedAt)
                        contents.Add(LapItemState.Read(item, lapItem.transform));
            int flags = box ? ((box.alchol ? 1 : 0) | (box.pharma ? 2 : 0) | (box.machineParts ? 4 : 0) |
                (box.textiles ? 8 : 0) | (box.tobacco ? 16 : 0) | (box.munitions ? 32 : 0)) : 0;
            return new LapCargoState { item = LapItemState.Read(lapItem), contents = contents.ToArray(),
                crateKind = box ? box.rndContents : -1, crateFlags = flags };
        }

        void RestoreLapWhenReady()
        {
            if (lapRestored || lapLoadFailed || !MainMenuC.Global || !CamReadyForLap()) return;
            try
            {
                LapCargoSave.EnsureLoaded();
                var state = LapCargoSave.Checkpoint;
                if (state != null && !ES3.LoadBool("savedStolenGoods"))
                {
                    var stage = new GameObject("Restoring passenger cargo");
                    try
                    {
                        var item = state.item.Spawn(MainMenuC.Global, stage.transform);
                        var basket = item.GetComponentInChildren<InventoryLogicC>(true);
                        var crate = item.GetComponent<BoxContentsC>();
                        if (crate)
                        {
                            crate.enabled = false;
                            crate.gameObject.AddComponent<RestoredLapCrate>();
                            int flags = state.crateFlags;
                            crate.rndContents = state.crateKind;
                            crate.alchol = (flags & 1) != 0; crate.pharma = (flags & 2) != 0; crate.machineParts = (flags & 4) != 0;
                            crate.textiles = (flags & 8) != 0; crate.tobacco = (flags & 16) != 0; crate.munitions = (flags & 32) != 0;
                            crate.spawnedItems = state.contents.Length;
                        }
                        foreach (var entry in state.contents)
                        {
                            Transform slot = item.transform;
                            foreach (int index in entry.slot) slot = slot.GetChild(index);
                            var child = entry.Spawn(MainMenuC.Global, slot);
                            if (crate)
                            {
                                child.crateSpawned = true;
                                child.transform.localPosition = entry.localPosition;
                                child.transform.localEulerAngles = entry.localAngles;
                            }
                            else StoreGoods(child, slot.GetComponent<InventoryRelayC>(), basket);
                        }
                        PlaceOnLap(item);
                    }
                    finally { Destroy(stage); }
                }
                lapRestored = true;
            }
            catch (Exception ex) { lapLoadFailed = true; Debug.LogError("[Umamusume companion] Restoring lap cargo: " + ex); }
        }

        bool CamReadyForLap()
        {
            var u = OutU();
            return Camera.main && u && u.uncleCarTransform && u.carLogic && u.carLogic.GetComponent<CarLogicC>().bootInventory;
        }

        internal void InspectLap(BorderLogicC border)
        {
            if (!lapItem) return;
            foreach (var item in lapItem.GetComponentsInChildren<ObjectPickupC>(true))
                if (item.inventoryPlacedAt && item.isTradeGood && item.supplyNumber == border.bannedNumber)
                {
                    border.bannedGoodsFound++;
                    item.BorderRemoveFromInventory();
                    if (item == lapItem) { lapItem = null; lapColliders.Clear(); }
                }
        }
    }
}
