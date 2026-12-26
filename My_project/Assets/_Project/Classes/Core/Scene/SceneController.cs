using System.Threading.Tasks;
using _Project.Scripts.MetricMap;
using _Project.Scripts.SystemMap;
using _Project.Scripts.Ships;
using _Project.Scripts.Thinker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace _Project.Scripts.Core.Scene
{
    public enum SceneId
    {
        Boot,
        MainMenu,
        GalaxyMap,
        SystemMap,
        MetricMap
    }

    public class SceneController
    {
        // Запрос живёт до границы хода. Между сценами переносим только координаты или ID.
        private (SceneId map, Vector2 point, int? ship)? _requested;
        private AsyncOperation _loading;
        private GameObject _systemView;
        private GameObject _metricView;
        public int? TrackedShipId { get; private set; }
        public Vector2 MetricCenter { get; private set; }
        public bool IsLoading => _loading != null && !_loading.isDone;

        // При входе в систему загружаем крупный план один раз, с выключенными камерой и вводом.
        internal void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _systemView = null;
                _metricView = null;
                if (scene.name != nameof(SceneId.SystemMap)) return;
                _systemView = ViewRoot<SystemMapRenderer>(scene).gameObject;
                _loading = SceneManager.LoadSceneAsync(nameof(SceneId.MetricMap), LoadSceneMode.Additive);
            }
            else if (scene.name == nameof(SceneId.MetricMap))
            {
                var renderer = ViewRoot<MetricMapRenderer>(scene);
                _metricView = renderer.gameObject;
                renderer.Prepare();
            }
        }

        // Камера, слои, свет, фон и интерфейс каждого масштаба включаются вместе.
        private static T ViewRoot<T>(UnityEngine.SceneManagement.Scene scene) where T : Component
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.TryGetComponent<T>(out var view)) return view;
            throw new System.InvalidOperationException($"В сцене {scene.name} отсутствует корневой {typeof(T).Name}");
        }

        public void RequestMap(SceneId map, Vector2 point = default, int? ship = null)
        {
            if (!IsLoading) _requested = (map, point, ship);
        }

        public void StopTracking()
        {
            if (IsLoading) return;
            TrackedShipId = null;
            if (_requested?.ship != null) _requested = null;
        }

        // Контроллер хода вызывает метод только на границе. Снимок нужен для фазы
        // полёта в показываемом ходе, а положение камеры берём из записи движения.
        internal bool PrepareMap(WorldSnapshot shown, int systemIndex)
        {
            if (IsLoading) return false;
            _loading = null;
            SceneId? destination = null;
            if (_requested is { } request)
            {
                _requested = null;
                TrackedShipId = request.ship;
                MetricCenter = request.point;
                destination = request.map;
            }

            if (TrackedShipId is int id)
            {
                var ships = shown.Systems[systemIndex].State.Ships;
                TrackedShipId = null;
                foreach (var ship in ships)
                {
                    if (ship.Uid.Id != id) continue;
                    TrackedShipId = id;
                    destination = ship.Warp.Phase == EShipWarpPhase.Warp ? SceneId.SystemMap : SceneId.MetricMap;
                    break;
                }
                // Если корабль исчез, сохраняем последний кадр камеры.
                if (!TrackedShipId.HasValue) return true;
            }

            if (!destination.HasValue || SceneManager.GetActiveScene().name == NameOf(destination.Value))
                return true;

            // Обе сцены используют один снимок. При смене масштаба новый ход можно показать сразу.
            if (_systemView && (destination == SceneId.SystemMap || destination == SceneId.MetricMap))
            {
                bool metric = destination == SceneId.MetricMap;
                var from = metric ? _systemView : _metricView;
                var to = metric ? _metricView : _systemView;
                if (!SceneManager.SetActiveScene(to.scene))
                    throw new System.InvalidOperationException($"Не удалось включить сцену {to.scene.name}");
                from.SetActive(false);
                to.SetActive(true);
                // Переключение возможно уже после LateUpdate камеры. Центр нужен в первом же кадре.
                if (TrackedShipId.HasValue) to.GetComponentInChildren<StarSystemCamera>().AlignToShip();
                return true;
            }

            // Выход в галактику выгружает обе локальные сцены.
            _loading = SceneManager.LoadSceneAsync(NameOf(destination.Value), LoadSceneMode.Single);
            return false;
        }

        /// Синхронная загрузка сцены (блокирующая).
        public static void Load(SceneId id)
        {
            SceneManager.LoadScene(NameOf(id));
        }
        /// Асинхронная загрузка сцены (через async/await).
        public static async Task LoadAsync(SceneId id)
        {
            var op = SceneManager.LoadSceneAsync(NameOf(id));
            while (op != null && !op.isDone)
            {
                await Task.Yield(); // ждем кадр
            }
        }
        /// Загрузить сцену через заданное время (секунды).
        public static async Task LoadWithDelay(SceneId id, float delaySeconds, bool async = true)
        {
            var safeSeconds = System.Math.Max(0f, delaySeconds);
            var delay = System.TimeSpan.FromSeconds(safeSeconds);
            await Task.Delay(delay);

            if (async)
                await LoadAsync(id);
            else
                Load(id);
        }
        /// Маппинг enum → имя сцены в билде.
        private static string NameOf(SceneId id)
        {
            switch (id)
            {
                case SceneId.Boot: return "Boot";
                case SceneId.MainMenu: return "MainMenu";
                case SceneId.GalaxyMap: return "GalaxyMap";
                case SceneId.SystemMap: return "SystemMap";
                case SceneId.MetricMap: return "MetricMap";
                default: return "MainMenu";
            }
        }
    }
}
