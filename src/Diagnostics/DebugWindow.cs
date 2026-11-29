#if DEBUG
using System;
using UnityEngine;

namespace UmamusumeCompanion
{
    public partial class DebugPanel
    {
        enum Page { Companion, Trip, Radio, Roadside }
        Page page;
        readonly Vector2[] scroll = new Vector2[4];
        static readonly string[] english = { "Companion", "Trip", "Radio" };
        static readonly string[] russian = { "Спутница", "Поездка", "Радио" };
        static readonly string[] englishWithRoadside = { "Companion", "Trip", "Radio", "Roadside Help" };
        static readonly string[] russianWithRoadside = { "Спутница", "Поездка", "Радио", "Помощь на дороге" };
        GUIStyle buttonStyle, headingStyle, titleStyle;
        float buttonWidth;
        bool details;
        float noticeUntil;
        int broadcastPreviewEpisode = 1;

        Func<bool> roadsideAvailable;
        Action closeRoadside;
        Action<bool> drawRoadside;
        delegate void BindWindow(Func<bool> toggle, out Func<bool> available, out Action close, out Action<bool> draw);

        void ConnectRoadside()
        {
            // Roadside Help is optional. Both mods also run independently.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType("RoadsideHelp.Panel", false);
                var method = type == null ? null : type.GetMethod("BindDebugWindow");
                if (method == null) continue;
                var bind = Delegate.CreateDelegate(typeof(BindWindow), method, false) as BindWindow;
                if (bind != null) bind(ToggleRoadside, out roadsideAvailable, out closeRoadside, out drawRoadside);
                break;
            }
        }

        static bool ToggleRoadside()
        {
            if (!Allowed || !inst || !inst.isActiveAndEnabled || !Camera.main) return false;
            if (!inst.open) inst.page = Page.Roadside;
            inst.Toggle();
            return true;
        }

        void OnGUI()
        {
            if (!open)
            {
                if (Time.unscaledTime < noticeUntil && result.Length != 0)
                {
                    float width = Mathf.Min(Screen.width - 16, 550);
                    GUI.Label(new Rect(8, 8, width, GUI.skin.box.CalcHeight(new GUIContent(result), width)), result, GUI.skin.box);
                }
                return;
            }
            bool ru = GameText.Russian;
            bool roadside = roadsideAvailable != null && roadsideAvailable();
            if (!roadside && page == Page.Roadside) page = Page.Companion;
            if (buttonStyle == null)
            {
                buttonStyle = new GUIStyle(GUI.skin.button) { wordWrap = true, fontSize = 14 };
                headingStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 15 };
                titleStyle = new GUIStyle(headingStyle) { fontSize = 18 };
            }
            float scale = Mathf.Max(1f, Screen.height / 900f);
            float availableWidth = Screen.width / scale;
            float w = Mathf.Min(642, availableWidth - 16);
            float h = Mathf.Min(586, Screen.height / scale - 16);
            buttonWidth = (w - 48) / 2;
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            var bounds = new Rect(8, 8, w, h);
            var color = GUI.color;
            GUI.color = new Color(.10f, .12f, .13f, .97f);
            GUI.DrawTexture(bounds, Texture2D.whiteTexture);
            GUI.color = color;
            GUILayout.BeginArea(bounds, GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(ru ? "Отладка Jalopy" : "Jalopy debug", titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button((ru ? "Закрыть" : "Close") + "  (Ctrl+" + KeyName() + ")", GUILayout.MinHeight(27))) Close();
            GUILayout.EndHorizontal();
            var tabs = roadside ? (ru ? russianWithRoadside : englishWithRoadside) : (ru ? russian : english);
            page = (Page)GUILayout.Toolbar((int)page, tabs, GUILayout.Height(32));
            if (Event.current.type == EventType.Repaint)
            {
                var bar = GUILayoutUtility.GetLastRect();
                float tabWidth = bar.width / tabs.Length;
                GUI.color = new Color(.45f, .82f, .74f);
                GUI.DrawTexture(new Rect(bar.x + (int)page * tabWidth + 3, bar.yMax - 3, tabWidth - 6, 3), Texture2D.whiteTexture);
                GUI.color = color;
            }
            scroll[(int)page] = GUILayout.BeginScrollView(scroll[(int)page]);
            switch (page)
            {
                case Page.Companion: DrawCompanion(); break;
                case Page.Trip: DrawTrip(); break;
                case Page.Radio: DrawRadio(); break;
                case Page.Roadside: drawRoadside(ru); break;
            }
            if (page != Page.Roadside)
            {
                GUILayout.Space(8);
                if (GUILayout.Button(GameText.Choose("Diagnostic details", "Подробности отладки") + (details ? "  ▴" : "  ▾"))) details = !details;
                if (details) GUILayout.Label(status + "\n" + status2 + (result.Length == 0 ? "" : "\n" + result));
            }
            GUILayout.EndScrollView();
            if (page != Page.Roadside && result.Length != 0) GUILayout.Label(result, GUI.skin.box, GUILayout.MaxHeight(66));
            GUILayout.EndArea();
            GUI.matrix = matrix;
        }

        void Heading(string en, string ru)
        {
            GUILayout.Space(5);
            GUILayout.Label(GameText.Choose(en, ru), headingStyle);
        }

        void DrawCompanion()
        {
            Heading(NamePatch.NameEn ?? "Companion", NamePatch.Name ?? "Спутница");
            Row(B("Follow / stop", "Следовать / остановиться", () => D(d => d.ToggleFollow())),
                B("Return to seat", "Вернуть на сиденье", () => D(d => d.DebugSeat("debug panel"))));
            Row(B("Go out / return", "Выйти / вернуться", Outing),
                B("Test gesture", "Показать жест", () => D(d => d.PlayGesture(null) ?? GameText.Choose("No gestures", "Нет жестов"))));
            Row(B("Lean on the open window", "Облокотиться на открытое окно", () => D(d => { d.ToggleLean(); return GameText.Choose("Window must be open", "Окно должно быть открыто"); })),
                B("Doze / wake up", "Усыпить / разбудить", () => D(d => d.DozeKey())));

            if (CharFeatures.Has("broadcast"))
            {
                Heading("Gold Ship’s show", "Передача Голд Шип");
                GUILayout.Label(BroadcastPreviewSelection());
                string progress = BroadcastProgress.DebugStatus;
                if (progress.Length > 0) GUILayout.Label(progress);
                Row(B("Previous episode", "Предыдущий выпуск", () => StepBroadcastPreview(-1)),
                    B("Next episode", "Следующий выпуск", () => StepBroadcastPreview(1)));
                Row(B("Play episode", "Проиграть выпуск", PlayBroadcastPreview, true));
            }
            if (CharFeatures.Has("road_run"))
                Row(B("Teleport to Suzuka’s run", "К месту пробежки Сузуки", () => ToSuzukaRun(false), true),
                    B("Test reverse run", "Тест забега назад", () => ToSuzukaRun(true), true));
            if (Trust.Here)
            {
                GUILayout.Label(Trust.Status);
                Row(B("Trust −1", "Доверие −1", () => Trust.DebugStep(-1)), B("Trust +1", "Доверие +1", () => Trust.DebugStep(1)));
            }
            if (CharFeatures.Has("boot_snack"))
            {
                Heading("Oguri’s snack", "Перекус Огури");
                Row(B("Preview snack", "Посмотреть анимацию", () => TestSnack(true)),
                    B("Eat one packet from the boot", "Съесть пачку из багажника", () => TestSnack(false)));
            }
            if (CharFeatures.Has("shopping"))
            {
                Heading("Morning shopping", "Утренние покупки");
                Row(B("Inspect supplies / prices", "Проверить запасы и цены", () => D(d => d.ShopPreview(FindMotel(d.GetComponent<UncleLogicC>())))),
                    B("Buy morning supplies", "Купить припасы", () => D(d => d.BuyMorningSupplies(FindMotel(d.GetComponent<UncleLogicC>()))), true));
                Row(B("Purchase receipt", "Посмотреть чек", () => D(d => d.ShopStatus)), B("Balance checks", "Проверить баланс цен", ShoppingRules.Checks));
            }
            if (CharFeatures.Has("pranks"))
            {
                Heading("Sweep’s pranks", "Проделки Свип");
                Row(B("Next prank", "Следующая проделка", () => Life.Current != null ? Life.Current.DebugPrank() : Missing()),
                    B("Radio trick", "Шутка с радио", () => Life.Current != null ? Life.Current.DebugRadioTrick() : Missing()));
                Row(B("Reach for the next control", "Потянуться к прибору", () => Life.Current != null ? Life.Current.DebugReach() : Missing()));
            }
            if (CharFeatures.Has("experiments"))
            {
                Heading("Tachyon’s experiments", "Опыты Тахион");
                Row(B("Next potion effect", "Следующий эффект зелья", () => D(d => d.DebugPotion())), B("Stop effect", "Снять эффект", CompanionDriver.DebugStopFx));
                Row(B("Offer a vial", "Предложить пробирку", () => D(d => d.DebugOffer())), B("Journal summary", "Журнал опытов", () => D(d => d.ExpSummaryNow())));
                Row(B("Prepare next additive", "Подготовить присадку", () => D(d => d.DebugAddonArm())), B("Pour additive", "Залить присадку", () => D(d => d.DebugAddonNow())));
                Row(B("Cancel additive", "Отменить присадку", () => D(d => d.DebugAddonStop())));
            }
            if (Luck.Mine)
            {
                Heading("Fortune", "Гадание");
                Row(B("Draw a new fortune", "Погадать заново", () => D(d => d.FortuneDebugRedraw())), B("Next luck level", "Следующий уровень удачи", () => D(d => d.FortuneDebugCycle())));
                Row(B("Test border luck", "Проверить удачу на границе", LuckBorder.DebugRoll));
            }
            if (CharFeatures.Has("souvenirs") || Souvenirs.Count > 0)
            {
                Heading("Dashboard souvenirs (" + Souvenirs.Count + "/6)", "Сувениры на панели (" + Souvenirs.Count + "/6)");
                Row(B("Place next souvenir", "Поставить следующий", Souvenirs.DebugNow), B("Remove souvenirs", "Убрать сувениры", Souvenirs.DebugRemove));
                if (Souvenirs.Here) Row(B("Queue all six", "Поставить все шесть по очереди", Souvenirs.DebugQueueAll));
            }
        }

        string BroadcastPreviewSelection()
        {
            string number = broadcastPreviewEpisode.ToString();
            return GameText.Choose("Episode " + number + " of " + BroadcastProgress.EpisodeCount,
                "Выпуск " + number + " из " + BroadcastProgress.EpisodeCount);
        }

        string StepBroadcastPreview(int delta)
        {
            int count = BroadcastProgress.EpisodeCount;
            broadcastPreviewEpisode = (broadcastPreviewEpisode - 1 + delta + count) % count + 1;
            return BroadcastPreviewSelection();
        }

        string PlayBroadcastPreview() => Life.Current != null ? Life.Current.DebugPlayBroadcast(broadcastPreviewEpisode) : Missing();

        static string Missing() { return GameText.Choose("Companion unavailable", "Спутница недоступна"); }

        void DrawTrip()
        {
            Heading("Route", "Маршрут");
            Row(B("Spawn roadside crate", "Создать ящик на обочине", SpawnRoadsideCrate), B("Probe roadside stop", "Найти место для остановки", RoadSpots.DebugProbe));
            Row(B("Short trip + engine", "Короткий маршрут и двигатель", () => { Owner.ShortTrip(); return ShortTripPatch.Armed ? GameText.Choose("Enabled", "Включено") : GameText.Choose("Disabled", "Выключено"); }),
                B("Reload into next town", "Перейти в следующий город", () => { Owner.JumpToNextTown(); return GameText.Choose("See console", "Подробности в консоли"); }, true));
            Heading("Motel and time", "Мотель и время");
            Row(B("To the motel now", "Перенестись к мотелю", ToMotel, true), B("Sleep in the motel bed now", "Лечь спать в мотеле", SleepNow, true));
            Row(B("Night drive (23:00)", "Ночная поездка (23:00)", NightDrive), B("+1 hour", "+1 час", AddHour));
            Row(B("Set 06:00", "Выставить 06:00", () => SetTime(6)), B("Set 23:00", "Выставить 23:00", () => SetTime(23)));
            Heading("Road events", "События в пути");
            Row(B("Thunder", "Гром", Thunder), B("Pothole", "Наехать на выбоину", Pothole));
            Row(B("Light crash", "Лёгкое столкновение", Crash), B("Route talk", "Разговор в пути", RouteTalk));
            Row(B("Talk on the way home", "Разговор на обратном пути", ReturnTrip.DebugNow));
            Heading("Japanese road", "Японская дорога");
            Row(B(JapanRoad.Armed ? "Cancel Japanese segment" : "Use on next leg", JapanRoad.Armed ? "Отменить японский участок" : "Добавить на следующий перегон", JapanRoad.DebugArm),
                B("Show segment nodes", "Показать узлы участка", JapanRoad.DebugShowNodes));
        }

        void DrawRadio()
        {
            Heading("Music", "Музыка");
            Row(B("Play radio and nod to the beat", "Включить радио и кивки в такт", RadioBob), B("Uma FM: next track", "Uma FM: следующий трек", UmaFm.DebugNext));
            Heading("News", "Новости");
            Row(B("News after this song", "Выпуск после этой песни", News.DebugArm), B("Reset heard news", "Сбросить историю выпусков", News.DebugResetHeard));
        }
    }
}
#endif
