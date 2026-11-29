using System;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace UmamusumeCompanion
{
    internal static class BroadcastProgress
    {
        internal const int EpisodeCount = 32;
        const int LegsEachWay = 6;
        const float CheckpointInterval = 30f;
        static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        static bool loaded, dirty, greeted;
        static int seed, completed, unlocked, turnAt;
        static int[] episodes;
        static float remaining, checkpointAt;

        static string StatePath => Path.Combine(CompanionStorage.SaveDirectory, "gold_ship_broadcast.txt");
        internal static bool Greeted => greeted;
        internal static int DueEpisode => remaining <= 0f && completed < unlocked ? episodes[completed] : 0;

#if DEBUG
        internal static string DebugStatus
        {
            get
            {
                if (!loaded) return "";
                string next = completed < unlocked ? episodes[completed].ToString() : GameText.Choose("none available", "нет доступных");
                int seconds = Mathf.CeilToInt(remaining);
                string clock = string.Format(Culture, "{0:00}:{1:00}", seconds / 60, seconds % 60);
                return GameText.Choose("Next in the road queue: " + next + " · Driving time left: " + clock,
                    "Следующий выпуск в поездке: " + next + " · Осталось проехать: " + clock);
            }
        }
#endif

        internal static void Apply()
        {
            var harmony = new Harmony("osobl.jalopy.umamusumecompanion.broadcast");
            var erase = AccessTools.Method(typeof(MainMenuClickersC), "EraseSaveData");
            if (erase != null) harmony.Patch(erase, postfix: new HarmonyMethod(typeof(BroadcastProgress), nameof(Reset)));
            var save = AccessTools.Method(typeof(MainMenuC), "SaveData", new[] { typeof(int) });
            if (save != null) harmony.Patch(save, prefix: new HarmonyMethod(typeof(BroadcastProgress), nameof(BeforeSave)));
        }

        static void BeforeSave(int __0)
        {
            if (__0 == 3) Reset(); // SaveAndReturnHome starts a fresh trip from the garage.
            else Flush();
        }

        internal static void ObserveRoute(RouteGeneratorC route)
        {
            Read();
            if (route == null) return;
            int level = Mathf.Clamp(route.routeLevel, 0, LegsEachWay);
            int step = Mathf.Min(level, LegsEachWay - 1);
            if (route.drivingTowardsHome)
            {
                // Turning the map page alone does not commit to a return leg.
                if (level == 0 || !route.routeGenerated) return;
                if (level > turnAt) { turnAt = level; dirty = true; }
                step = turnAt + (turnAt - level);
            }
            int limit = (step + 1) * EpisodeCount / (LegsEachWay * 2);
            if (limit > unlocked) { unlocked = limit; dirty = true; }
            if (dirty && Time.realtimeSinceStartup >= checkpointAt) Flush();
        }

        internal static void Advance(float dt)
        {
            if (remaining <= 0f || dt <= 0f) return;
            remaining = Mathf.Max(0f, remaining - dt);
            dirty = true;
            if (remaining == 0f || Time.realtimeSinceStartup >= checkpointAt) Flush();
        }

        internal static void Greet()
        {
            greeted = dirty = true;
            Flush();
        }

        internal static void Complete(int episode)
        {
            if (episode != DueEpisode) return;
            completed++;
            remaining = UnityEngine.Random.Range(240f, 360f);
            dirty = true;
            Flush();
        }

        static void Reset()
        {
            loaded = dirty = greeted = false;
            episodes = null;
            completed = unlocked = turnAt = 0;
            remaining = checkpointAt = 0f;
            try { File.Delete(StatePath); }
            catch (Exception e) { Debug.LogWarning("[Umamusume companion] broadcast reset failed: " + e.Message); }
        }

        static void Read()
        {
            if (loaded) return;
            loaded = true;
            seed = Guid.NewGuid().GetHashCode();
            int firstLimit = EpisodeCount / (LegsEachWay * 2);
            unlocked = firstLimit;
            try
            {
                if (File.Exists(StatePath))
                    foreach (string line in File.ReadAllLines(StatePath))
                    {
                        int split = line.IndexOf('=');
                        if (split < 0) continue;
                        string value = line.Substring(split + 1);
                        switch (line.Substring(0, split))
                        {
                            case "seed": int.TryParse(value, NumberStyles.Integer, Culture, out seed); break;
                            case "completed": int.TryParse(value, NumberStyles.Integer, Culture, out completed); break;
                            case "unlocked": int.TryParse(value, NumberStyles.Integer, Culture, out unlocked); break;
                            case "turn": int.TryParse(value, NumberStyles.Integer, Culture, out turnAt); break;
                            case "remaining": float.TryParse(value, NumberStyles.Float, Culture, out remaining); break;
                            case "greeted": greeted = value == "1"; break;
                        }
                    }
            }
            catch (Exception e) { Debug.LogWarning("[Umamusume companion] broadcast load failed: " + e.Message); }
            completed = Mathf.Clamp(completed, 0, EpisodeCount);
            unlocked = Mathf.Clamp(unlocked, Mathf.Max(firstLimit, completed), EpisodeCount);
            turnAt = Mathf.Clamp(turnAt, 0, LegsEachWay);
            remaining = float.IsNaN(remaining) ? 0f : Mathf.Clamp(remaining, 0f, 360f);
            episodes = new int[EpisodeCount];
            for (int i = 0; i < episodes.Length; i++) episodes[i] = i + 1;
            var random = new System.Random(seed);
            for (int i = episodes.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                int episode = episodes[i];
                episodes[i] = episodes[j];
                episodes[j] = episode;
            }
        }

        internal static void Flush()
        {
            if (!dirty) return;
            checkpointAt = Time.realtimeSinceStartup + CheckpointInterval;
            try
            {
                string path = StatePath, pending = path + ".tmp";
                Directory.CreateDirectory(CompanionStorage.SaveDirectory);
                File.WriteAllText(pending, "seed=" + seed.ToString(Culture) + "\ncompleted=" + completed.ToString(Culture)
                    + "\nunlocked=" + unlocked.ToString(Culture) + "\nturn=" + turnAt.ToString(Culture)
                    + "\nremaining=" + remaining.ToString("R", Culture) + "\ngreeted=" + (greeted ? "1" : "0") + "\n");
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
                dirty = false;
            }
            catch (Exception e) { Debug.LogWarning("[Umamusume companion] broadcast save failed: " + e.Message); }
        }
    }
}
