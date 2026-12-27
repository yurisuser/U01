using System.Collections;
using System.Threading.Tasks;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.MetricMap;
using _Project.Scripts.SystemMap;
using _Project.Scripts.Ships;
using _Project.Scripts.Thinker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace _Project.Scripts.Core.Scene
{
    public class SceneController
    {
        // Запрос живёт до границы хода. Между сценами переносим только координаты или ID.
        private (ESceneId map, Vector2 point, int? ship)? _requested;
        private GameObject _galaxyView;
        private GameObject _systemView;
        private GameObject _metricView;
        public int? TrackedShipId { get; private set; }
        public Vector2 MetricCenter { get; private set; }
        public bool IsLoading { get; private set; }

        // Открываем галактику и подгружаем скрытый обзор системы один раз.
        internal IEnumerator OpenGalaxy()
        {
            IsLoading = true;
            yield return SceneManager.LoadSceneAsync(nameof(ESceneId.GalaxyMap), LoadSceneMode.Single);
            _galaxyView = ViewRoot(ESceneId.GalaxyMap);
            _galaxyView.SetActive(true);
            yield return SceneManager.LoadSceneAsync(nameof(ESceneId.SystemMap), LoadSceneMode.Additive);
            _systemView = ViewRoot(ESceneId.SystemMap);
            IsLoading = false;
        }

        private static GameObject ViewRoot(ESceneId map)
        {
            var scene = SceneManager.GetSceneByName(NameOf(map));
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponent<MapRoot>()) return root;
            throw new System.InvalidOperationException($"В сцене {map} отсутствует {nameof(MapRoot)}");
        }

        // Покидаемая карта остаётся видимой, пока готовится её смена. Одновременно загружены максимум две.
        private IEnumerator ReturnToGalaxy()
        {
            IsLoading = true;
            yield return SceneManager.UnloadSceneAsync(_metricView.scene);
            _metricView = null;
            yield return SceneManager.LoadSceneAsync(nameof(ESceneId.GalaxyMap), LoadSceneMode.Additive);
            _galaxyView = ViewRoot(ESceneId.GalaxyMap);
            Show(_systemView, _galaxyView);
            IsLoading = false;
        }

        private IEnumerator EnterLocalSystem()
        {
            IsLoading = true;
            Show(_galaxyView, _systemView);
            yield return SceneManager.UnloadSceneAsync(_galaxyView.scene);
            _galaxyView = null;
            yield return SceneManager.LoadSceneAsync(nameof(ESceneId.MetricMap), LoadSceneMode.Additive);
            _metricView = ViewRoot(ESceneId.MetricMap);
            _metricView.GetComponent<MetricMapRenderer>().Prepare();
            IsLoading = false;
        }

        // Камеру, ввод, звук и слои карты переключаем вместе.
        private void Show(GameObject from, GameObject to)
        {
            if (!SceneManager.SetActiveScene(to.scene))
                throw new System.InvalidOperationException($"Не удалось включить сцену {to.scene.name}");
            from.SetActive(false);
            to.SetActive(true);
            // Переключение возможно уже после LateUpdate камеры.
            if (TrackedShipId.HasValue) to.GetComponentInChildren<StarSystemCamera>().AlignToShip();
        }

        public void RequestMap(ESceneId map, Vector2 point = default, int? ship = null)
        {
            if (IsLoading || (map == ESceneId.MetricMap && !_metricView)) return;
            _requested = (map, point, ship);
        }

        public void StopTracking()
        {
            if (IsLoading) return;
            TrackedShipId = null;
            if (_requested?.ship != null) _requested = null;
        }

        // Контроллер хода вызывает метод только на границе. Снимок нужен для фазы
        // полёта в показываемом ходе, а положение камеры берём из записи движения.
        internal bool PrepareMap(WorldSnapshot shown, GameStateService state)
        {
            if (IsLoading) return false;
            int systemIndex = state.SelectedSystemIndex;
            ESceneId? destination = null;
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
                    destination = ship.Warp.Phase == EShipWarpPhase.Warp ? ESceneId.SystemMap : ESceneId.MetricMap;
                    break;
                }
                // Если корабль исчез, сохраняем последний кадр камеры.
                if (!TrackedShipId.HasValue) return true;
            }

            if (!destination.HasValue || SceneManager.GetActiveScene().name == NameOf(destination.Value))
                return true;

            if (destination == ESceneId.GalaxyMap)
            {
                state.SelectedService.ClearSelected();
                state.DeactivateLocalSystem(); // При наличии пилота ручной выбор не действует.
                if (_galaxyView)
                {
                    Show(_systemView, _galaxyView);
                    return true;
                }
                GameBootstrap.Instance.StartCoroutine(ReturnToGalaxy());
                return false;
            }

            if (_galaxyView && _galaxyView.activeSelf)
            {
                if (systemIndex < 0) return true;
                state.SelectedService.ClearSelected();
                if (state.IsRemoteView)
                {
                    Show(_galaxyView, _systemView);
                    return true;
                }
                state.ActivateLocalFromSelectedSystem();
                GameBootstrap.Instance.StartCoroutine(EnterLocalSystem());
                return false;
            }

            // Переход между двумя локальными масштабами не требует загрузки.
            if (destination == ESceneId.MetricMap) Show(_systemView, _metricView);
            else Show(_metricView, _systemView);
            return true;
        }

        /// Синхронная загрузка сцены (блокирующая).
        public static void Load(ESceneId id)
        {
            SceneManager.LoadScene(NameOf(id));
        }
        /// Асинхронная загрузка сцены (через async/await).
        public static async Task LoadAsync(ESceneId id)
        {
            var op = SceneManager.LoadSceneAsync(NameOf(id));
            while (op != null && !op.isDone)
            {
                await Task.Yield(); // ждем кадр
            }
        }
        /// Загрузить сцену через заданное время (секунды).
        public static async Task LoadWithDelay(ESceneId id, float delaySeconds, bool async = true)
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
        private static string NameOf(ESceneId id)
        {
            switch (id)
            {
                case ESceneId.Boot: return "Boot";
                case ESceneId.MainMenu: return "MainMenu";
                case ESceneId.GalaxyMap: return "GalaxyMap";
                case ESceneId.SystemMap: return "SystemMap";
                case ESceneId.MetricMap: return "MetricMap";
                default: return "MainMenu";
            }
        }
    }
}
