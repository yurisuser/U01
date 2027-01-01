using System;
using System.IO;
using System.Linq;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Core.GameState.GameStateMembers.SelectedObj;
using _Project.Scripts.Core.Scene;
using _Project.Scripts.SystemMap;
using _Project.Scripts.MetricMap;
using _Project.Scripts.Ships;
using _Project.Scripts.GalaxyMap.Runtime;
using _Project.Scripts.Const;
using _Project.Scripts.Thinker;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;

namespace _Project.Scripts.Editor
{
    // Только для запуска из командной строки на изолированной копии.
    [InitializeOnLoad]
    public static class SceneTurnVerification
    {
        private static int _stage;
        private static double _start;
        private static int _expected;
        private static int _system;
        private static int _firstSystem;
        private static int _visits;
        private static int _ship;
        private static Camera _galaxyCamera;
        private static bool _withPilot;
        private static MemoryStream _startSave;
        private static int _initialCalculations;
        private static int _observed;
        // Четыре хода в галактике, по одному в B и C, затем ещё один в A.
        private static readonly PatrolTurnSample[] ReferencePatrol = new PatrolTurnSample[7];
        private static bool _revisited;
        private static bool _seenWarp;
        private static bool _seenExit;
        private static Vector3 _warpPoint;
        private static Vector2 _point;
        private static (Camera camera, Transform ship, Transform star) _overview;
        private static (Camera camera, Transform ship, Transform star) _closeUp;

        static SceneTurnVerification()
        {
            if (Application.isBatchMode && SessionState.GetBool(nameof(SceneTurnVerification), false))
                Register();
        }

        public static void Run() => StartTest(false);
        public static void RunOverview() => StartTest(true);

        private static void StartTest(bool withPilot)
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Запускайте проверку в пакетном режиме");
            // Сначала открываем карты по отдельности, как в редакторе до нажатия Play.
            CheckEditorCamera(ESceneId.GalaxyMap);
            CheckEditorCamera(ESceneId.SystemMap);
            CheckEditorCamera(ESceneId.MetricMap);
            SessionState.SetBool(nameof(SceneTurnVerification), true);
            SessionState.SetBool(nameof(RunOverview), withPilot);
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/Boot.unity");
            // Даём редактору завершить инициализацию индекса до смены домена.
            EditorApplication.delayCall += StartWhenReady;
        }

        private static void CheckEditorCamera(ESceneId map)
        {
            var scene = EditorSceneManager.OpenScene($"Assets/_Project/Scenes/{map}.unity");
            var camera = Camera.main;
            if (!camera || camera.gameObject.scene != scene || !camera.isActiveAndEnabled ||
                camera.targetDisplay != 0 || camera.targetTexture != null)
                throw new InvalidOperationException($"В редакторе {map} нет активной камеры для Display 1");
            Debug.Log($"EDITOR_CAMERA_PASS {map}");
        }

        private static void StartWhenReady()
        {
            if (EditorApplication.isUpdating || EditorApplication.isCompiling)
            {
                EditorApplication.delayCall += StartWhenReady;
                return;
            }
            Register();
            EditorApplication.EnterPlaymode();
        }

        private static void Register()
        {
            _withPilot = SessionState.GetBool(nameof(RunOverview), false);
            SceneManager.sceneLoaded -= SeatTestPilot;
            if (_withPilot) SceneManager.sceneLoaded += SeatTestPilot;
            _start = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        // Только в отдельном проверочном мире, после Awake ядра и до подготовки первого хода.
        private static void SeatTestPilot(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "Boot" || !Application.isPlaying) return;
            SceneManager.sceneLoaded -= SeatTestPilot;
            // Пять патрульных остаются под управлением NPC. Игроку даём отдельный корабль.
            var state = GameBootstrap.GameState;
            var owner = FractionService.GetAll().Single(f => f.FractionType == EFractionTypes.Player);
            var ship = ShipCreator.CreateShip(owner, default);
            state.Current.Systems[0].State.Ships.Add(ship);
            state.Current.SeatPlayer(UIDService.Create(EEntityType.Individ), 0, ship.Uid.Id);
            if (!state.TryOrder(ship.Uid.Id, new ShipOrder { Type = EOrderType.Hold }))
                throw new InvalidOperationException("Личный корабль не принял первый приказ");
        }

        private static void Poll()
        {
            try
            {
                if (EditorApplication.timeSinceStartup - _start > 120)
                    throw new TimeoutException($"Переход между сценами, шаг {_stage}, {SceneManager.GetActiveScene().name}, ход {GameBootstrap.GameState.CurrentTurnNumber}");
                if (!EditorApplication.isPlaying || !GameBootstrap.Instance) return;
                var state = GameBootstrap.GameState;
                string scene = SceneManager.GetActiveScene().name;
                var maps = GameBootstrap.Instance.Scenes;
                if (maps.IsLoading) return;
                if (_withPilot)
                {
                    PollOverview(state, scene);
                    return;
                }
                switch (_stage)
                {
                    case 0 when scene == "GalaxyMap" && state.AtBoundary:
                        SettlementVerification.VerifyStart(state.Galaxy);
                        _expected = state.CurrentTurnNumber + 1;
                        state.SetRequestedRunMode(ERunMode.Step);
                        _stage++;
                        break;
                    case 1 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        var star = UnityEngine.Object.FindFirstObjectByType<StarGalaxyMapClick>();
                        if (!star || !star.System.HasValue) throw new InvalidOperationException("Нет звезды");
                        star.SendMessage("OnDoubleLeftClick", SendMessageOptions.RequireReceiver);
                        _firstSystem = _system = state.SelectedSystemIndex;
                        _stage++;
                        break;
                    case 2 when scene == "SystemMap" && state.AtBoundary:
                        CheckPause(state);
                        CheckLoadedViews(scene);
                        var overview = Camera.main;
                        var cursor = new Vector2(overview.pixelWidth * 0.35f, overview.pixelHeight * 0.5f);
                        _point = overview.ScreenToWorldPoint(cursor);
                        DoubleClick(overview, cursor);
                        overview.transform.position += Vector3.right; // Точка уже задана в координатах системы.
                        _stage++;
                        break;
                    case 3 when scene == "MetricMap" && state.AtBoundary:
                        CheckPause(state);
                        CheckLoadedViews(scene);
                        CheckMetricView();
                        if (Vector2.Distance(Camera.main.transform.position, _point) > 0.001f)
                            throw new InvalidOperationException("Не сохранена точка щелчка");
                        Escape<MetricMapRenderer>();
                        _stage++;
                        break;
                    case 4 when scene == "SystemMap" && state.AtBoundary:
                        CheckPause(state);
                        CheckLoadedViews(scene);
                        if (!_revisited)
                        {
                            _revisited = true;
                            var second = Camera.main;
                            // В пакетном режиме при 640 × 480 справа находится панель объекта.
                            var position2 = new Vector2(second.pixelWidth * 0.25f, second.pixelHeight * 0.3f);
                            _point = second.ScreenToWorldPoint(position2);
                            DoubleClick(second, position2);
                            _stage = 3;
                            break;
                        }
                        _expected++;
                        state.SetRequestedRunMode(ERunMode.Auto);
                        _stage++;
                        break;
                    case 5 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        CheckPatrol(state);
                        var camera = Camera.main;
                        var ships = state.GetActiveLocalSystem().Value.State.CurrShipSnapshots;
                        // Выбираем короткий патрульный рейс без изменения снимков или скорости игры.
                        var ship = ships[0];
                        float shortest = float.PositiveInfinity;
                        foreach (var candidate in ships)
                        {
                            if (!candidate.Warp.HasWarpDestination) continue;
                            float length = Vector3.Distance(candidate.Position, candidate.Warp.WarpDestination);
                            if (length >= shortest) continue;
                            shortest = length;
                            ship = candidate;
                        }
                        _ship = ship.Uid.Id;
                        var layer = UnityEngine.Object.FindFirstObjectByType<SystemMapShipRenderer>();
                        if (!layer.TryGetPosition(_ship, out var center)) throw new InvalidOperationException("Нет модели патруля");
                        camera.orthographicSize = 20;
                        camera.transform.position = new Vector3(center.x, center.y, camera.transform.position.z);
                        DoubleClick(camera, camera.pixelRect.center);
                        _expected++;
                        _stage++;
                        break;
                    case 6 when state.CurrentTurnNumber == _expected && state.TurnProgress < 1:
                        CheckPatrol(state);
                        var followed = state.GetActiveLocalSystem().Value.State.Ships.Find(s => s.Uid.Id == _ship);
                        var phase = followed.Warp.Phase;
                        string requiredScene = phase == EShipWarpPhase.Warp ? "SystemMap" : "MetricMap";
                        if (scene != requiredScene)
                            throw new InvalidOperationException($"Ход {_expected}, фаза {phase}, открыта {scene}");
                        CheckLoadedViews(scene);
                        if (scene == "MetricMap") CheckMetricView();
                        var tracked = UnityEngine.Object.FindFirstObjectByType<SystemMapShipRenderer>();
                        if (maps.TrackedShipId != _ship || !tracked.TryGetPosition(_ship, out var position) ||
                            Vector2.Distance(position, Camera.main.transform.position) > 0.001f)
                            throw new InvalidOperationException("Камера потеряла корабль");
                        if (phase == EShipWarpPhase.Warp)
                        {
                            _seenWarp = true;
                            _warpPoint = followed.Work.Current.Command.Point;
                        }
                        else if (_seenWarp && !_seenExit)
                        {
                            if (followed.Work.CompletedOn != _expected || followed.Work.Current.Command.Point == _warpPoint ||
                                followed.CurrentSpeed != ShipSpeed.GetMetricMaxSpeed(followed))
                                throw new InvalidOperationException("При выходе из варпа нет движения к следующей точке");
                            _seenExit = true;
                        }
                        if (!_seenExit || phase != EShipWarpPhase.Charging)
                        {
                            _expected++;
                            break;
                        }
                        Debug.Log($"WARP_TRACKING_PASS: корабль {_ship}, следующая зарядка на ходу {_expected}");
                        state.SetRequestedRunMode(ERunMode.Paused);
                        Escape<MetricMapRenderer>();
                        _stage++;
                        break;
                    case 7 when scene == "SystemMap" && state.AtBoundary:
                        CheckPause(state);
                        if (maps.TrackedShipId.HasValue) throw new InvalidOperationException("Осталось сопровождение");
                        CheckPatrol(state);
                        _expected++;
                        state.SetRequestedRunMode(ERunMode.Auto);
                        _stage++;
                        break;
                    case 8 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        Escape<SystemMapRenderer>();
                        if (state.RunMode != ERunMode.Auto || state.RequestedRunMode != ERunMode.Paused ||
                            state.AtBoundary || scene != "SystemMap")
                            throw new InvalidOperationException("Esc не запросил паузу в автоматическом режиме");
                        _stage++;
                        break;
                    case 9 when scene == "GalaxyMap":
                        CheckPause(state);
                        CheckGalaxy();
                        // Игра продолжается прямо на карте галактики.
                        state.SetRequestedRunMode(ERunMode.Auto);
                        _expected++;
                        _stage++;
                        break;
                    case 10 when scene == "GalaxyMap" && state.CurrentTurnNumber == _expected && state.TurnProgress < 1:
                        CheckGalaxy();
                        state.SetRequestedRunMode(ERunMode.Paused);
                        _stage++;
                        break;
                    case 11 when scene == "GalaxyMap" && state.AtBoundary:
                        CheckPause(state);
                        CheckGalaxy();
                        _visits++;
                        _system = (_firstSystem + _visits % 3) % state.Galaxy.Length;
                        state.SelectSystemByIndex(_system);
                        maps.RequestMap(ESceneId.SystemMap);
                        _stage++;
                        break;
                    case 12 when scene == "SystemMap" && state.AtBoundary:
                        CheckPause(state);
                        CheckActiveView(scene);
                        var layerNow = UnityEngine.Object.FindFirstObjectByType<SystemMapShipRenderer>();
                        int currentShip = state.Galaxy[_system].State.Ships[0].Uid.Id;
                        if (Camera.main != _overview.camera || !layerNow.TryGetPosition(currentShip, out _) ||
                            (_system != _firstSystem && layerNow.TryGetPosition(_ship, out _)) ||
                            maps.TrackedShipId.HasValue || state.SelectedService.SelectedObjectService.GetSelectedObject() != null ||
                            SceneManager.GetSceneByName("GalaxyMap").isLoaded || !SceneManager.GetSceneByName("MetricMap").isLoaded)
                            throw new InvalidOperationException("После смены системы потеряна камера или остались старые данные");
                        if (_visits < 3)
                        {
                            Escape<SystemMapRenderer>();
                            _stage = 11;
                            break;
                        }
                        // Escape с крупного плана сохраняет автоматический режим.
                        var view = Camera.main;
                        DoubleClick(view, new Vector2(view.pixelWidth * 0.25f, view.pixelHeight * 0.3f));
                        _stage++;
                        break;
                    case 13 when scene == "MetricMap" && state.AtBoundary:
                        CheckPause(state);
                        state.SetRequestedRunMode(ERunMode.Auto);
                        _expected++;
                        _stage++;
                        break;
                    case 14 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        CheckActiveView("MetricMap");
                        Escape<MetricMapRenderer>();
                        if (state.RequestedRunMode != ERunMode.Auto)
                            throw new InvalidOperationException("Возврат с крупного плана запросил паузу");
                        _expected++;
                        _stage++;
                        break;
                    case 15 when scene == "SystemMap" && state.CurrentTurnNumber == _expected:
                        CheckActiveView(scene);
                        if (state.RunMode != ERunMode.Auto || Camera.main != _overview.camera)
                            throw new InvalidOperationException("Смена масштаба нарушила автоматический режим");
                        Debug.Log("MAP_REUSE_PASS: одна камера обзора в A, B, C и снова в A");
                        Debug.Log("SCENE_VERIFICATION_PASS");
                        Finish(0);
                        break;
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(1);
            }
        }

        // Оба прогона начинаются с одного сохранения. Первый показ уже подготовлен внутри него.
        private static void RestartPatrol()
        {
            _startSave.Position = 0;
            GameBootstrap.Instance.VerificationTurns.Load(_startSave);
            _expected = _observed = 0;
            _initialCalculations = GameBootstrap.Instance.LocalCalculationCount;
        }

        // Одинаковый темп в обоих прогонах. Последние три хода разделены посещениями B, C и A.
        private static void AdvancePatrol(GameStateService state)
        {
            if (_expected == 0)
            {
                _expected = ReferencePatrol.Length - 3;
                state.SetRequestedRunMode(ERunMode.Auto);
                return;
            }
            _expected++;
            state.SetRequestedRunMode(ERunMode.Step);
        }

        // В автоматическом режиме граница может пройти между двумя обновлениями редактора.
        private static void ObservePatrol()
        {
            try
            {
                var state = GameBootstrap.GameState;
                int turn = state.CurrentTurnNumber;
                if (turn != ++_observed || turn > _expected || state.TurnProgress != 1)
                    throw new InvalidOperationException($"Пропущена граница патруля, ожидалась {_observed}, получена {turn}");
                CheckActiveView(_stage == 2 ? "GalaxyMap" : "SystemMap");
                var sample = new PatrolTurnSample();
                if (_stage == 1) ReferencePatrol[turn - 1] = sample;
                else ReferencePatrol[turn - 1].Compare(sample);
                if (turn == _expected && state.RunMode == ERunMode.Auto)
                    state.SetRequestedRunMode(ERunMode.Paused);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(1);
            }
        }

        // После каждого показа подготовлен ровно один новый ход, даже при смене карты на паузе.
        private static void CheckPatrolBoundary(GameStateService state)
        {
            CheckPause(state);
            int count = GameBootstrap.Instance.LocalCalculationCount - _initialCalculations;
            if (count != _expected || _observed != _expected)
                throw new InvalidOperationException($"К ходу {_expected} выполнено {count} локальных расчётов");
        }

        // В A остаётся пилот, в B и C открываем статический обзор той же камерой.
        private static void PollOverview(GameStateService state, string scene)
        {
            if (scene == "Boot") return;
            if (state.PlayerSystemIndex != 0) throw new InvalidOperationException("Потерян пилот в A");
            switch (_stage)
            {
                case 0 when scene == "GalaxyMap" && state.AtBoundary:
                    CheckActiveView(scene);
                    _system = 0;
                    OpenSystem(state, _system);
                    _stage++;
                    break;
                case 1 when scene == "SystemMap" && state.AtBoundary && state.CurrentTurnNumber == _expected:
                    CheckLoadedViews(scene);
                    if (_expected == 0)
                    {
                        _startSave = new MemoryStream();
                        GameBootstrap.Instance.VerificationTurns.Save(_startSave);
                        state.BoundaryReached += ObservePatrol;
                        RestartPatrol();
                    }
                    else CheckPatrolBoundary(state);
                    if (_expected < ReferencePatrol.Length)
                    {
                        AdvancePatrol(state);
                        break;
                    }

                    RestartPatrol();
                    _startSave.Dispose();
                    _startSave = null;
                    var ship = state.Galaxy[0].State.Ships[0];
                    state.SelectedService.SetSelected(0, ship.Uid, ESelectedObjectType.Ship);
                    Escape<SystemMapRenderer>();
                    _stage++;
                    break;
                case 2 when scene == "GalaxyMap" && state.AtBoundary && state.CurrentTurnNumber == _expected:
                    CheckPatrolBoundary(state);
                    CheckGalaxy();
                    if (ReferenceEquals(_galaxyCamera, null)) _galaxyCamera = Camera.main;
                    if (Camera.main != _galaxyCamera) throw new InvalidOperationException("Галактика загружена повторно");
                    if (_expected == 0)
                    {
                        AdvancePatrol(state);
                        break;
                    }
                    _system = ++_visits % 3;
                    OpenSystem(state, _system);
                    _stage = _system == 0 ? 5 : 3;
                    break;
                case 3 when scene == "SystemMap" && state.AtBoundary:
                    CheckPatrolBoundary(state);
                    CheckActiveView(scene);
                    var layer = UnityEngine.Object.FindFirstObjectByType<SystemMapShipRenderer>();
                    if (!state.IsRemoteView || Camera.main != _overview.camera || !_galaxyCamera ||
                        _galaxyCamera.isActiveAndEnabled || SceneManager.GetSceneByName("MetricMap").isLoaded ||
                        state.SelectedService.SelectedObjectService.GetSelectedObject() != null ||
                        layer.TryGetPosition(state.Galaxy[0].State.Ships[0].Uid.Id, out _) ||
                        layer.TryGetPosition(state.Galaxy[_system].State.Ships[0].Uid.Id, out _))
                        throw new InvalidOperationException("Удалённый обзор показывает текущую обстановку");
                    DoubleClick(Camera.main, Camera.main.pixelRect.center);
                    AdvancePatrol(state);
                    _stage++;
                    break;
                case 4 when state.CurrentTurnNumber == _expected && state.AtBoundary:
                    CheckPatrolBoundary(state);
                    CheckActiveView("SystemMap");
                    var local = state.Galaxy[0].State;
                    if (state.ActiveLocalSystemIndex != 0 || ReferenceEquals(local.Ships, local.CurrShipSnapshots) ||
                        SceneManager.GetSceneByName("MetricMap").isLoaded || !state.IsRemoteView)
                        throw new InvalidOperationException("Просмотр B изменил локальную запись A");
                    Escape<SystemMapRenderer>();
                    _stage = 2;
                    break;
                case 5 when scene == "SystemMap" && state.AtBoundary && state.CurrentTurnNumber == _expected:
                    CheckPatrolBoundary(state);
                    CheckActiveView(scene);
                    if (Camera.main != _overview.camera || _galaxyCamera || state.IsRemoteView ||
                        !SceneManager.GetSceneByName("MetricMap").isLoaded ||
                        !UnityEngine.Object.FindFirstObjectByType<SystemMapShipRenderer>()
                            .TryGetPosition(state.Galaxy[0].State.Ships[0].Uid.Id, out _))
                        throw new InvalidOperationException("Не восстановлен локальный обзор A");
                    if (_expected < ReferencePatrol.Length)
                    {
                        AdvancePatrol(state);
                        break;
                    }
                    Debug.Log($"MOTION_VERIFICATION_PASS loaded=1 calculated={_expected - 1} patrol={SimulationConsts.ShipsPerSystem} player=1 " +
                              $"samplesPerShip={SimulationConsts.LocalStepsPerTurn + 1} extraCalculations=0");
                    Debug.Log("OVERVIEW_VERIFICATION_PASS");
                    Finish(0);
                    break;
            }
        }

        // Идём через обработчик звезды, чтобы проверить ввод после повторного показа галактики.
        private static void OpenSystem(GameStateService state, int index)
        {
            var id = state.Galaxy[index].Uid;
            var galaxy = UnityEngine.Object.FindFirstObjectByType<GalaxyMapRenderer>();
            foreach (var model in galaxy.Spawned)
            {
                var star = model.GetComponent<StarGalaxyMapClick>();
                if (!star || !star.System.HasValue || !star.System.Value.Uid.Equals(id)) continue;
                star.SendMessage("OnDoubleLeftClick", SendMessageOptions.RequireReceiver);
                return;
            }
            throw new InvalidOperationException("Система отсутствует на карте");
        }

        private static void CheckLoadedViews(string active)
        {
            CheckView("SystemMap", active, ref _overview);
            CheckView("MetricMap", active, ref _closeUp);
            CheckActiveView(active);
        }

        private static void CheckGalaxy()
        {
            CheckActiveView("GalaxyMap");
            var scene = SceneManager.GetSceneByName("SystemMap");
            if (!scene.isLoaded || scene.GetRootGameObjects()[0].activeSelf ||
                SceneManager.GetSceneByName("MetricMap").isLoaded || _closeUp.camera ||
                !_overview.camera || _overview.camera.gameObject.scene != scene)
                throw new InvalidOperationException("В галактике требуется скрытый обзор без крупного плана");
        }

        private static void CheckActiveView(string active)
        {
            var audio = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            var input = UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
            if (Camera.allCamerasCount != 1 || !Camera.main || Camera.main.gameObject.scene.name != active ||
                audio.Length != 1 || !audio[0].isActiveAndEnabled || audio[0].gameObject.scene.name != active ||
                input.Length != 1 || !input[0].isActiveAndEnabled || input[0].gameObject.scene.name != active)
                throw new InvalidOperationException("Одновременно включены две карты или пропала камера, ввод или звук");
        }

        // Повторная загрузка сцены, пересоздание корабля или звезды изменили бы ссылки.
        private static void CheckView(string name, string active, ref (Camera camera, Transform ship, Transform star) saved)
        {
            var scene = SceneManager.GetSceneByName(name);
            if (!scene.isLoaded) throw new InvalidOperationException($"Карта {name} не подготовлена");
            var root = scene.GetRootGameObjects()[0];
            var camera = root.GetComponentInChildren<Camera>(true);
            var ship = root.transform.Find("ShipsLayer").GetChild(0);
            var star = root.transform.Find("GeoLayer/StarRoot").GetChild(0);
            if (root.activeSelf != (name == active) || !camera || camera.isActiveAndEnabled != root.activeSelf)
                throw new InvalidOperationException($"Неверная активность карты {name}");
            if (ReferenceEquals(saved.camera, null)) saved = (camera, ship, star);
            if (saved.camera != camera || saved.ship != ship || saved.star != star)
                throw new InvalidOperationException($"В карте {name} заново создана камера или модель");
        }

        private static void CheckPause(GameStateService state)
        {
            if (!state.AtBoundary || state.CurrentTurnNumber != _expected || state.TurnProgress != 1 ||
                state.RunMode != ERunMode.Paused || state.SelectedSystemIndex != _system)
                throw new InvalidOperationException("Сменилась система или нарушена граница хода");
        }

        private static void CheckPatrol(GameStateService state)
        {
            var snapshots = state.GetActiveLocalSystem()?.State.CurrShipSnapshots;
            if (state.ActiveLocalSystemIndex != _system || snapshots == null || snapshots.Count != SimulationConsts.ShipsPerSystem)
                throw new InvalidOperationException("Неверная система или число кораблей");
            foreach (var ship in snapshots)
                if (ship.Work.Behavior != EShipBehavior.Patrol || ship.Work.Current.Command.Type != ECommandType.Move)
                    throw new InvalidOperationException($"Корабль №{ship.Uid.Id} не патрулирует");
        }

        private static void CheckMetricView()
        {
            var camera = Camera.main;
            var background = GameObject.Find("BackGround");
            if (!camera || !camera.GetComponent<MetricMapCameraController>() ||
                !UnityEngine.Object.FindFirstObjectByType<MetricMapRenderer>() ||
                UnityEngine.Object.FindFirstObjectByType<SystemMapRenderer>() ||
                !background || background.GetComponent<Canvas>().worldCamera != camera)
                throw new InvalidOperationException("Не подключены камера, рендерер или фон метрической сцены");
        }

        // В пакетном режиме нет физической мыши. Вызываем тот же обработчик экрана.
        private static void DoubleClick(Camera view, Vector2 cursor)
        {
            view.SendMessage("HandleClick", cursor, SendMessageOptions.RequireReceiver);
            view.SendMessage("HandleClick", cursor, SendMessageOptions.RequireReceiver);
        }

        private static void Escape<T>() where T : MonoBehaviour =>
            UnityEngine.Object.FindFirstObjectByType<T>().SendMessage("OnEscPressed", SendMessageOptions.RequireReceiver);

        private static void Finish(int result)
        {
            if (_withPilot && GameBootstrap.Instance) GameBootstrap.GameState.BoundaryReached -= ObservePatrol;
            SessionState.EraseBool(nameof(SceneTurnVerification));
            SessionState.EraseBool(nameof(RunOverview));
            SceneManager.sceneLoaded -= SeatTestPilot;
            EditorApplication.update -= Poll;
            EditorApplication.Exit(result);
        }
    }
}
