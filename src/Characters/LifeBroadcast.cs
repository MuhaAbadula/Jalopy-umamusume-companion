using UnityEngine;

namespace UmamusumeCompanion
{
    public partial class Life
    {
        const float BroadcastLineGap = 0.45f;
        const float BroadcastRetryGap = 8f;

        enum BroadcastPhase { Idle, Opening, Setup, Punchline, SignOff }

        bool BroadcastHere { get { return CharFeatures.Has("broadcast"); } }
        internal System.Action<string, System.Action<bool>> BroadcastSay;
        BroadcastPhase broadcastPhase;
        bool broadcastRadioOn, broadcastSpeaking, broadcastStarted;
        float broadcastReadyAt, broadcastRetryAt;
        int broadcastLineId;

        void ResetBroadcast()
        {
            CancelBroadcast(Time.time);
            broadcastRadioOn = false;
            broadcastStarted = false;
        }

        bool BroadcastInEpisode => broadcastPhase == BroadcastPhase.Setup || broadcastPhase == BroadcastPhase.Punchline;

        void CancelBroadcast(float now)
        {
            if (BroadcastInEpisode) broadcastRetryAt = now + BroadcastRetryGap;
            if (broadcastSpeaking) broadcastLineId++;
            broadcastSpeaking = false;
            broadcastPhase = BroadcastPhase.Idle;
        }

        void BroadcastStep(float now, float dt, bool inCar, bool asleep)
        {
            if (car == null || radio == null)
            {
                ResetBroadcast();
                return;
            }
            if (dt <= 0f || (MainMenuC.Global != null && MainMenuC.Global.isPaused != 0)) return;

            BroadcastProgress.ObserveRoute(route);
            bool listening = inCar && logic != null && logic.isSat && !asleep && playerCtl != null && playerCtl.isSat && BroadcastSay != null;
            bool on = car.radioOn;
            if (on != broadcastRadioOn)
            {
                bool endShow = !on && listening && broadcastStarted;
                CancelBroadcast(now);
                broadcastRadioOn = on;
                broadcastStarted = false;
                float settle = Mathf.Max(0.65f, radio.tweenTime + 0.25f);
                if (on)
                {
                    var volume = radio.radioVolume != null ? radio.radioVolume.GetComponent<RadioVolLogicC>() : null;
                    if (volume != null && volume.volumeSetting == 0) settle += 1.5f; // the stock loud-radio remark
                }
                else
                {
                    nextRadioOk = Mathf.Max(nextRadioOk, now + 90f);
                    BroadcastProgress.Flush();
                    if (endShow) broadcastPhase = BroadcastPhase.SignOff;
                }
                broadcastReadyAt = now + settle;
            }

            if (!listening || (on && !BroadcastHasPower()))
            {
                CancelBroadcast(now);
                return;
            }
            if (on && SpeedKmh() > 5f) BroadcastProgress.Advance(dt);

#if DEBUG
            if (debugBroadcastPlaying) return;
#endif
            if (broadcastSpeaking || now < broadcastReadyAt) return;
            int episode = BroadcastProgress.DueEpisode;
            if (broadcastPhase != BroadcastPhase.SignOff && (!on || episode == 0 || now < broadcastRetryAt)) return;
            if (News.BulletinInProgress || ReturnTrip.Playing
                || !string.IsNullOrEmpty(logic.dialogueConvoItem) || (CanSay != null && !CanSay())) return;

            if (broadcastPhase == BroadcastPhase.SignOff)
            {
                Emote("smile", 2f, 0.9f);
                SayBroadcast("radio_off_by_player", BroadcastPhase.SignOff, 0);
            }
            else if (!BroadcastProgress.Greeted)
            {
                BroadcastProgress.Greet();
                SayBroadcast("radio_on", BroadcastPhase.Opening, 0);
            }
            else if (broadcastPhase == BroadcastPhase.Punchline)
                SayBroadcast("broadcast_" + episode + "b", BroadcastPhase.Punchline, episode);
            else
                SayBroadcast("broadcast_" + episode + "a", BroadcastPhase.Setup, episode);
        }

        void SayBroadcast(string key, BroadcastPhase phase, int episode)
        {
            broadcastPhase = phase;
            broadcastSpeaking = true;
            int lineId = ++broadcastLineId;
            BroadcastSay(key, heard =>
            {
                if (lineId != broadcastLineId) return;
                broadcastSpeaking = false;
                if (episode != 0 && (!heard || car == null || !car.radioOn || !BroadcastHasPower() || !logic.isSat || !playerCtl.isSat))
                {
                    CancelBroadcast(Time.time);
                    return;
                }
                if (phase == BroadcastPhase.Punchline) BroadcastProgress.Complete(episode);
                broadcastPhase = phase == BroadcastPhase.Setup ? BroadcastPhase.Punchline : BroadcastPhase.Idle;
                broadcastReadyAt = Time.time + BroadcastLineGap;
            });
            if (broadcastSpeaking)
            {
                if (phase != BroadcastPhase.SignOff) broadcastStarted = true;
                Debug.Log("[Umamusume companion] broadcast: " + key);
            }
        }

        bool BroadcastHasPower()
        {
            var performance = car.GetComponent<CarPerformanceC>();
            if (performance == null || performance.installedBattery == null) return false;
            var battery = performance.installedBattery.GetComponent<EngineComponentC>();
            return battery != null && battery.Condition > 0f && (battery.charge > 0f || car.engineOn);
        }

#if DEBUG
        bool debugBroadcastPlaying;

        internal string DebugPlayBroadcast(int episode)
        {
            if (!BroadcastHere || !Enabled || BroadcastSay == null || (episode < 1 || episode > BroadcastProgress.EpisodeCount))
                return GameText.Choose("Gold Ship’s episode is unavailable", "Выпуск Голд Шип недоступен");
            if (!CanHearBroadcastPreview())
                return GameText.Choose("Sit with Gold Ship in the car and make sure she’s awake", "Сядь с Голд Шип в машину и убедись, что она не спит");
            if (debugBroadcastPlaying || broadcastSpeaking || broadcastPhase != BroadcastPhase.Idle || !CanStartBroadcastPreviewLine())
                return GameText.Choose("Wait for the current dialogue or broadcast to finish", "Дождись конца разговора или передачи");

            string first = "broadcast_" + episode + "a", second = "broadcast_" + episode + "b";
            if (HasLine == null || !HasLine(first) || !HasLine(second))
                return GameText.Choose("An episode line is missing in this language", "В этом языке отсутствует реплика выпуска");
            logic.StartCoroutine(PlayBroadcastPreview(first, second));
            return debugBroadcastPlaying
                ? GameText.Choose("Started episode " + episode, "Запущен выпуск " + episode)
                : GameText.Choose("The dialogue window is unavailable", "Диалоговое окно недоступно");
        }

        bool CanHearBroadcastPreview() => Current == this && Enabled && inCarNow && !asleepNow && Doze.Phase == DozePhase.Awake
            && logic != null && logic.isSat && playerCtl != null && playerCtl.isSat;

        bool CanStartBroadcastPreviewLine() => (MainMenuC.Global == null || MainMenuC.Global.isPaused == 0)
            && !News.BulletinInProgress && !ReturnTrip.Playing && string.IsNullOrEmpty(logic.dialogueConvoItem)
            && CanSay != null && CanSay();

        System.Collections.IEnumerator PlayBroadcastPreview(string first, string second)
        {
            debugBroadcastPlaying = true;
            try
            {
                foreach (string key in new[] { first, second })
                {
                    while (CanHearBroadcastPreview() && !CanStartBroadcastPreviewLine()) yield return null;
                    if (!CanHearBroadcastPreview()) yield break;

                    bool? heard = null;
                    BroadcastSay(key, value => heard = value);
                    if (heard == false) yield break;
                    Debug.Log("[Umamusume companion] broadcast preview: " + key);
                    while (!heard.HasValue && CanHearBroadcastPreview()) yield return null;
                    if (heard != true) yield break;
                    if (key == first) yield return new WaitForSeconds(BroadcastLineGap);
                }
            }
            finally { debugBroadcastPlaying = false; }
        }
#endif
    }
}
