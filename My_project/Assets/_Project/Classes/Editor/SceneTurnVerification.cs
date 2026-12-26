using System;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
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
        private static int _ship;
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

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Запускайте проверку в пакетном режиме");
            SessionState.SetBool(nameof(SceneTurnVerification), true);
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/Boot.unity");
            // Даём редактору завершить инициализацию индекса до смены домена.
            EditorApplication.delayCall += StartWhenReady;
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
            _start = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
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
                switch (_stage)
                {
                    case 0 when scene == "GalaxyMap" && state.AtBoundary:
                        _expected = state.CurrentTurnNumber + 1;
                        state.SetRequestedRunMode(ERunMode.Step);
                        _stage++;
                        break;
                    case 1 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        var star = UnityEngine.Object.FindFirstObjectByType<StarGalaxyMapClick>();
                        if (!star || !star.System.HasValue) throw new InvalidOperationException("Нет звезды");
                        star.SendMessage("OnDoubleLeftClick", SendMessageOptions.RequireReceiver);
                        _system = state.SelectedSystemIndex;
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
                        state.SetRequestedRunMode(ERunMode.Step);
                        _stage++;
                        break;
                    case 8 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        Escape<SystemMapRenderer>();
                        _stage++;
                        break;
                    case 9 when scene == "GalaxyMap":
                        CheckPause(state);
                        if (SceneManager.GetSceneByName("SystemMap").isLoaded || SceneManager.GetSceneByName("MetricMap").isLoaded ||
                            _overview.camera || _closeUp.camera)
                            throw new InvalidOperationException("После выхода в галактику в памяти остались локальные карты");
                        Debug.Log("MAP_REUSE_PASS: обе камеры и модели сохранены до выхода из системы");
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

        private static void CheckLoadedViews(string active)
        {
            CheckView("SystemMap", active, ref _overview);
            CheckView("MetricMap", active, ref _closeUp);
            if (Camera.allCamerasCount != 1 || !Camera.main || Camera.main.gameObject.scene.name != active ||
                UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Length != 1 ||
                UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length != 1)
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
                if (ship.Work.Behavior != ShipBehavior.Patrol || ship.Work.Current.Command.Type != CommandType.Move)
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
            SessionState.EraseBool(nameof(SceneTurnVerification));
            EditorApplication.update -= Poll;
            EditorApplication.Exit(result);
        }
    }
}
