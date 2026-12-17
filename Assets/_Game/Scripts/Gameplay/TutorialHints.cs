using Jam.Player;
using UnityEngine;

namespace Jam.Gameplay
{
    /// <summary>
    /// Текущая задача фотографа, подсказки по действиям и озвученные мысли героя.
    /// </summary>
    public class TutorialHints : MonoBehaviour
    {
        public IntroLetter letter;
        public HandObscura hand;
        public PortableCamera portable;
        public Darkroom darkroom;
        public MargaretAI margaret;
        public PlateInventory inventory;

        [Header("Начало: обскура поднимается сама")]
        public float demoDelay = 1.2f;
        public float demoSeconds = 2.5f;

        [Header("Обучение (один раз, по событию)")]
        public string tLetter = "Стекло помнит этот дом лучше, чем его хозяин.";
        public string tAligned = "Вот. Отсюда они смотрели в объектив.";
        public string tDark = "Темно. Пластине нужно больше времени… а мне — больше тишины.";
        public string tLit = "Так лучше. При свечах они и снимались.";
        public string tBlank = "Пусто.";

        [Header("Маргарет")]
        public string mFirstSeen = "Женщина… Она не из прошлого. Она здесь сейчас — и слушает.";
        public string mLightOut = "Она гасит свет. Она не хочет, чтобы дом снимали.";
        public string mDeath = "Холодно… Она идёт на шаги. Надо двигаться тише.";

        [Header("Сцена 5: посмертный портрет")]
        public string s5Seen = "У стойки — её тень. Она всё ещё ждёт, когда её снимут.";
        public string s5Posed = "Она пришла. Стоит, как тогда… не дышать.";
        public string s5Failed = "Смазана. Я закрыл слишком рано — а она стояла до конца.";

        [Header("Проявленные сцены 1–6")]
        public string[] developed =
        {
            "Все за столом. И один стул зачем-то повёрнут к двери.",
            "Такие спокойные. Словно ничего ещё не случилось.",
            "Они звали кого-то. И все смотрят на пустой стул.",
            "Он жжёт письма. Или снимки. Хотел что-то забыть.",
            "Она стоит слишком ровно. Так стоят только на последнем снимке.",
            "Штатив… сумка… Это же мой пиджак. Это я.",
        };

        [Header("Если застрял (секунды без нужного шага)")]
        public float stuckObscura = 60f;
        public string stuckObscuraText = "Дом не покажет себя просто так. Надо смотреть сквозь стекло.";
        public float stuckSpot = 90f;
        public string stuckSpotText = "Снимки в прихожей кто-то уже снимал. Надо встать там же, где стоял он.";
        public float stuckShutter = 30f;
        public string stuckShutterText = "Ставлю штатив и открываю заслонку. И не отпускаю, пока не кончится выдержка.";
        public float stuckDevelop = 120f;
        public string stuckDevelopText = "Пластина ничего не стоит, пока не проявлена. Красный свет — там проявочная.";
        public float stuckPose = 120f;
        public string stuckPoseText = "На посмертных портретах ждут, пока фотограф откроет заслонку. Она ждёт меня.";

        [Header("Кнопки — серой строкой, без слов")]
        public string keyObscura = "ПКМ";
        public string keyCamera = "F   ·   E";
        public string keyCandle = "E";

        bool _started, _raised, _aligned, _placed, _poseOpened, _posed;
        float _tStart, _tRaised, _tAligned, _tHasPlate = -1f, _tPoseOpened;
        int _deaths;
        CameraStation _station;
        StoryDirector _story;
        GearPickup _gear;
        enum PracticeStep { None, Gear, Shutter, Collect, Develop }
        PracticeStep _step;
        float _stepSince;

        void Start()
        {
            if (!margaret) margaret = FindAnyObjectByType<MargaretAI>();
            if (!inventory && portable) inventory = portable.inventory;
            if (portable) _station = portable.GetComponent<CameraStation>();
            _gear = FindAnyObjectByType<GearPickup>();
            if (hand) player = hand.GetComponentInParent<FirstPersonController>();
            if (_station) _station.ExposureRuined += OnExposureRuined;

            // камеры берут в проявочной: обучение начинается с них, а не сразу после письма
            if (GearPickup.Waiting) GearPickup.Taken += OnLetterClosed;
            else if (letter) letter.Closed += OnLetterClosed;
            else OnLetterClosed();
            if (letter) letter.Closed += ShowOpeningObjective;

            if (hand)
            {
                hand.Raised += OnRaised;
                hand.SceneAligned += OnAligned;
            }
            if (portable) portable.Placed += OnPlaced;
            if (darkroom) darkroom.PlatesDeveloped += OnDeveloped;
            _story = StoryDirector.Instance ? StoryDirector.Instance : FindAnyObjectByType<StoryDirector>();
            if (_story) _story.SceneDeveloped += OnSceneDeveloped;

            Candelabra.LitByPlayer += OnCandelabraLit;
            if (margaret)
            {
                margaret.Posed += OnPosed;
                margaret.DousedCandle += OnDousedCandle;
                margaret.CaughtPlayer += OnCaught;
            }
        }

        void OnDestroy()
        {
            GearPickup.Taken -= OnLetterClosed;
            Candelabra.LitByPlayer -= OnCandelabraLit;
            if (letter)
            {
                letter.Closed -= OnLetterClosed;
                letter.Closed -= ShowOpeningObjective;
            }
            if (hand)
            {
                hand.Raised -= OnRaised;
                hand.SceneAligned -= OnAligned;
            }
            if (portable) portable.Placed -= OnPlaced;
            if (_station) _station.ExposureRuined -= OnExposureRuined;
            if (darkroom) darkroom.PlatesDeveloped -= OnDeveloped;
            if (_story) _story.SceneDeveloped -= OnSceneDeveloped;
            if (margaret)
            {
                margaret.Posed -= OnPosed;
                margaret.DousedCandle -= OnDousedCandle;
                margaret.CaughtPlayer -= OnCaught;
            }
            if (PlateCounterUI.Instance) PlateCounterUI.Instance.ShowObjective(null, 0, 0);
        }

        void OnRaised(HandObscura h)
        {
            if (_raised) return;
            _raised = true;
            _tRaised = Time.time;
        }

        void OnPlaced(PortableCamera p) => _placed = true;

        void OnPosed(MargaretAI m)
        {
            if (_posed) return;
            _posed = true;
            Thoughts.Once("s5_posed", s5Posed);
        }

        void OnDousedCandle(MargaretAI m, Candelabra c) => Thoughts.Once("m_light_out", mLightOut);

        void OnExposureRuined(CameraStation station)
        {
            if (!PlateCounterUI.Instance || (player && player.InputLocked)) return;
            PlateCounterUI.Instance.ShowHint(station.holdToExpose
                ? GameLanguage.Get("Выдержка сорвана. При съёмке держите E и оставайтесь рядом.")
                : GameLanguage.Get("Выдержка сорвана. Откройте заслонку заново и оставайтесь рядом."));
        }

        void OnLetterClosed()
        {
            _started = true;
            _tStart = Time.time;
            // герой сам смотрит сквозь стекло — игрок видит, что делает обскура, до всяких слов про кнопку
            Invoke(nameof(Demo), GearPickup.Enabled ? 3.5f : demoDelay); // сначала «Shift — бег», потом обскура
        }

        void Demo()
        {
            if (hand) hand.Demo(demoSeconds);
            Thoughts.Once("t_letter", tLetter, keyObscura);
        }

        void ShowOpeningObjective()
        {
            CenterHint.Show(GameLanguage.Get("Чтобы упокоить Маргарет, повторите шесть снимков из семейного альбома.\n") +
                GameLanguage.Get("Начните с учебного кадра.\nWASD — ходить   ·   E — действие   ·   Tab — помощь"), 8f);
        }

        void OnAligned(HandObscura h, PastScene s)
        {
            if (!_aligned) { _aligned = true; _tAligned = Time.time; }
            if (s && s.requireMargaretSharp)
            {
                if (!_poseOpened) { _poseOpened = true; _tPoseOpened = Time.time; }
                Thoughts.Once("s5_seen", s5Seen);
            }
            else if (portable && portable.IsCarried && Thoughts.Once("t_aligned", tAligned) && PlateCounterUI.Instance)
                PlateCounterUI.Instance.ShowHint(GameLanguage.Get("Ракурс найден. F — поставить камеру."));
        }

        void OnCandelabraLit(Candelabra c) => Thoughts.Once("t_lit", tLit);

        void OnDeveloped(Darkroom d, System.Collections.Generic.IReadOnlyList<Exposure.Plate> plates)
        {
            bool any = false, blank = false;
            foreach (var p in plates) { if (p.Blank) blank = true; else any = true; }
            if (blank && !any) Thoughts.Once("t_blank", tBlank);
            // сцена с Маргарет открыта, но ни одна пластина её не засчитала
            if (_posed && plates.Count > 0) StartCoroutine(CheckPoseLater());
        }

        void OnSceneDeveloped(PastScene s)
        {
            if (!s || s.index < 1 || s.index > developed.Length) return;
            Thoughts.Once($"s{s.index}_dev", developed[s.index - 1]);
        }

        void OnCaught(MargaretAI m)
        {
            // первые две смерти — мысль после возрождения; дальше игрок уже понял
            if (++_deaths > 2) return;
            Invoke(nameof(SayDeath), 3.5f);
        }

        void SayDeath() => Thoughts.Say(_deaths == 1 ? "m_death_1" : "m_death_2", mDeath);

        // сюжет засчитывает пластины по тому же событию — смотрим чуть позже, осталась ли сцена неснятой
        System.Collections.IEnumerator CheckPoseLater()
        {
            yield return new WaitForSeconds(1f);
            var gate = PastScene.All.Find(s => s && s.requireMargaretSharp && s.Current == PastScene.State.Visible);
            if (gate) Thoughts.Once("s5_failed", s5Failed);
        }

        void Update()
        {
            if (!_started || Door.GhostMode) return;
            float now = Time.time;

            // свет: выдержка пошла в темноте
            if (_station && _station.InDark) Thoughts.Once("t_dark", tDark);

            // Маргарет впервые в обскуре
            if (hand && hand.IsRaised && margaret && !Thoughts.WasSaid("m_first_seen") && SeesMargaret())
            {
                Thoughts.Once("m_first_seen", mFirstSeen);
                if (PlateCounterUI.Instance)
                    PlateCounterUI.Instance.ShowHint(GameLanguage.Get("Маргарет рядом. Ищите сцены прошлого по снимкам в альбоме."));
            }

            // Сюжетные ракурсы закрыты до первой проявки. Не зовём к ним во время обучения.
            if ((_gear && !_gear.Completed) || (player && player.InputLocked)) return;
            // ---- если застрял ----
            // без текста: герой ещё раз сам поднимает обскуру
            if (!_raised && now - _tStart > stuckObscura && Thoughts.Once("stuck_obscura", stuckObscuraText, keyObscura) && hand)
                hand.Demo(demoSeconds);
            // без текста: из комнаты с ближайшей сценой время от времени доносится щелчок затвора — эхо прошлого
            if (_raised && !_aligned && portable && portable.IsCarried && now - _tRaised > stuckSpot)
            {
                Thoughts.Once("stuck_spot", stuckSpotText);
                EchoEvery(ref _nextEcho, 9f, NearestViewPoint(), "scene_align");
            }
            if (_aligned && !_placed && portable && portable.IsCarried && now - _tAligned > stuckShutter)
                Thoughts.Once("stuck_shutter", _station && _station.holdToExpose ? stuckShutterText : null,
                    _station && _station.holdToExpose ? GameLanguage.Get("F — штатив · держать E") : GameLanguage.Get("F — штатив · E — заслонка"));

            bool hasPlate = inventory && inventory.Count > 0;
            if (hasPlate && _tHasPlate < 0f) _tHasPlate = now;
            else if (!hasPlate) _tHasPlate = -1f;
            if (_tHasPlate >= 0f && now - _tHasPlate > stuckDevelop) Thoughts.Once("stuck_develop", stuckDevelopText);

            // без текста: у стойки шепчет — она ждёт
            if (_poseOpened && !_posed && now - _tPoseOpened > stuckPose)
            {
                Thoughts.Once("stuck_s5", stuckPoseText);
                var gate = PastScene.All.Find(x => x && x.requireMargaretSharp && x.posePoint);
                if (gate) EchoEvery(ref _nextWhisper, 12f, gate.posePoint.position, "margaret_whisper");
            }
        }

        void LateUpdate()
        {
            var hud = PlateCounterUI.Instance;
            if (!hud || !_story || !portable || !_station) return;
            bool allStoryShotsDeveloped = _story.StoryShotTotal > 0 && _story.DevelopedStoryShots == _story.StoryShotTotal;
            if (Door.GhostMode || allStoryShotsDeveloped || (player && player.InputLocked))
            {
                hud.ShowObjective(null, 0, 0);
                return;
            }

            bool tutorialComplete = !_gear || _gear.Completed;
            string objective = PracticeReminder(tutorialComplete) ?? PhotoObjective(tutorialComplete);
            if (player && player.IsSneaking && !player.ForceSneak) objective = GameLanguage.Get("Тихий шаг\n") + objective;
            hud.ShowObjective(objective, _story.DevelopedStoryShots,
                tutorialComplete ? _story.StoryShotTotal : 0);
        }

        string PracticeReminder(bool complete)
        {
            if (complete) return null;
            var step = GearPickup.Waiting ? PracticeStep.Gear :
                _station.Current == CameraStation.State.Exposing ? PracticeStep.None :
                _station.Current == CameraStation.State.PlateReady ? PracticeStep.Collect :
                inventory && inventory.Count > 0 ? PracticeStep.Develop : PracticeStep.Shutter;
            if (_step != step)
            {
                _step = step;
                _stepSince = Time.time;
            }
            if (Time.time - _stepSince < 30f) return null;
            return step switch
            {
                PracticeStep.Gear => GameLanguage.Get("Под красной лампой на столе лежит обскура. Наведите на неё взгляд и нажмите E."),
                PracticeStep.Shutter when !_station.holdToExpose => GameLanguage.Get("В прихожей подойдите к штативу. Нажмите E и дождитесь щелчка."),
                PracticeStep.Collect when _station.CollectTutorialCamera => GameLanguage.Get("Посмотрите на штатив в прихожей и нажмите F, чтобы забрать камеру с пластиной."),
                PracticeStep.Develop => GameLanguage.Get("Вернитесь к красной лампе. Посмотрите на кювету и нажмите E."),
                _ => null
            };
        }

        string PhotoObjective(bool tutorialComplete)
        {
            if (GearPickup.Waiting) return GameLanguage.Get("Возьмите обскуру у верстака с красным светом.");
            if (darkroom && darkroom.Busy) return GameLanguage.Get("Пластина проявляется…");
            if (_station.Current == CameraStation.State.Exposing)
                return _station.holdToExpose ? GameLanguage.Get("Держите E и оставайтесь рядом с камерой.") : GameLanguage.Get("Оставайтесь рядом до конца выдержки.");
            if (_station.Current == CameraStation.State.PlateReady && inventory && inventory.HasRoom)
            {
                if (_station.CollectTutorialCamera)
                {
                    if (player && portable && portable.interactor &&
                        Vector3.Distance(player.transform.position, _station.transform.position) > portable.interactor.range)
                        return GameLanguage.Get("Вернитесь в прихожую и посмотрите на камеру. Заберите её вместе с пластиной.");
                    return GameLanguage.Get("Пробный снимок готов. E или F — забрать камеру и пластину.");
                }
                return !portable.PickupLocked
                    ? GameLanguage.Get("Выдержка завершена. E — взять пластину, F — сложить камеру с пластиной.")
                    : GameLanguage.Get("Выдержка завершена. E — взять пластину.");
            }
            if (inventory && inventory.Count > 0) return GameLanguage.Get("Проявите пластину у верстака с красным светом.");
            if (!tutorialComplete) return GameLanguage.Get("Вернитесь к учебной камере в прихожей. E — открыть заслонку.");
            if (portable.IsCarried) return GameLanguage.Get("Альбом (J) подскажет ракурс. Найдите сцену через обскуру (ПКМ).");
            if (_gear && !_gear.CameraTaken) return GameLanguage.Get("Заберите камеру в прихожей (F) и посмотрите альбом.");
            return _station.holdToExpose ? GameLanguage.Get("У камеры удерживайте E, чтобы начать съёмку.") : GameLanguage.Get("У камеры нажмите E, чтобы открыть заслонку.");
        }

        float _nextEcho, _nextWhisper;

        static void EchoEvery(ref float next, float period, Vector3? at, string sound)
        {
            if (at == null || Time.time < next) return;
            next = Time.time + period;
            Jam.Audio.JamAudio.Play(sound, at.Value + Vector3.up * 1.2f);
        }

        Vector3? NearestViewPoint()
        {
            if (!player) player = FindAnyObjectByType<FirstPersonController>();
            Vector3 me = player ? player.transform.position : transform.position;
            PastScene best = null;
            float bestD = float.MaxValue;
            foreach (var x in PastScene.All)
            {
                if (!x || !x.IsActive || !x.viewPoint) continue;
                float d = (x.viewPoint.position - me).sqrMagnitude;
                if (d < bestD) { bestD = d; best = x; }
            }
            return best ? best.viewPoint.position : null;
        }

        FirstPersonController player;

        bool SeesMargaret()
        {
            var eyes = hand.eyes ? hand.eyes.transform : null;
            if (!eyes) return false;
            Vector3 to = margaret.transform.position + Vector3.up * 1.4f - eyes.position;
            if (to.magnitude > 9f || Vector3.Angle(eyes.forward, to) > 25f) return false;
            return Candelabra.SameRoom(eyes.position, eyes.position + to);
        }
    }
}
