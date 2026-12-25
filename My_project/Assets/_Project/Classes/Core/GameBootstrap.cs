using System.Collections;
using System.IO;
using UnityEngine.InputSystem;
using _Project.Scripts.Const;
using _Project.DataAccess;             // для каталога и прогрева БД
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Core.Input;
using _Project.Scripts.Core.Scene;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Thinker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace _Project.Scripts.Core
{
    /// <summary>Точка входа игры: создаёт контекст, стейт и запускает симуляцию.</summary>
    public sealed class GameBootstrap : MonoBehaviour
    {
        private static GameStateService _gameState;
        [SerializeField] private double turnPlaybackSeconds = SimulationConsts.DefaultPlaybackSeconds;
        private TurnController _turns;
        private TurnCalculation _calculation;
        private double _previousFrameTime;
        private string SavePath => Path.Combine(Application.persistentDataPath, "turn.u01");

        /// <summary>Глобальный сервис состояния игры.</summary>
        public static GameStateService GameState
        {
            get
            {
                if (_gameState == null)
                    _gameState = new GameStateService();

                return _gameState;
            }
        }

        /// <summary>Синглтон экземпляра GameBootstrap.</summary>
        public static GameBootstrap Instance { get; private set; }

        /// <summary>Менеджер сцен.</summary>
        public SceneController Scenes { get; } = new SceneController();
        /// <summary>Контроллер ввода.</summary>
        public InputController Input { get; } = new InputController();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            if (_gameState == null)
                _gameState = new GameStateService();

            CatalogPreloader.PreloadAll(forceReload: true); // прогреваем все каталоги в память
            StarNameCatalog.Initialize();

            var galaxy = GalaxyCreator.Create();
            int start = FleetSetup.Populate(galaxy);
            _gameState.SetGalaxy(galaxy);
            if (start >= 0)
            {
                _gameState.SelectSystemByIndex(start);
                UnityEngine.Debug.Log($"Стартовый корабль игрока в системе {galaxy[start].Name} (индекс {start})");
            }
            _gameState.DeactivateLocalSystem(); // До входа в SystemMap локальная симуляция всегда отключена.

            _calculation = new TurnCalculation();
            _turns = new TurnController(_gameState, _calculation, turnPlaybackSeconds);
            _previousFrameTime = Time.realtimeSinceStartupAsDouble;
            SceneManager.sceneLoaded += OnSceneLoaded;

            StartCoroutine(LoadMainMenuDelayed());
        }

        private void Update()
        {
            Input?.Update();
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.f5Key.wasPressedThisFrame) _turns.RequestSave(SavePath);
            if (keyboard.f9Key.wasPressedThisFrame && _turns.CanSave && File.Exists(SavePath))
            {
                using var input = File.OpenRead(SavePath);
                _turns.Load(input);
                _previousFrameTime = Time.realtimeSinceStartupAsDouble;
            }
        }

        private void LateUpdate()
        {
            // Unity поставляет только прошедшее время. Расчётный шаг движения от кадра не зависит.
            double now = Time.realtimeSinceStartupAsDouble;
            int shown = _gameState.CurrentTurnNumber;
            _turns?.Tick(now - _previousFrameTime);
            // Работа на границе до публикации не расходует длительность нового показа.
            _previousFrameTime = shown == _gameState.CurrentTurnNumber ? now : Time.realtimeSinceStartupAsDouble;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            _calculation?.Dispose();
        }

        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, LoadSceneMode mode)
        {
            if (_gameState == null)
                return;

            if (scene.name == "SystemMap")
            {
                _gameState.ActivateLocalFromSelectedSystem(); // Локал активен только в сцене системы.
                return;
            }

            _gameState.DeactivateLocalSystem(); // Во всех прочих сценах локал не тикается.
        }

        private IEnumerator LoadMainMenuDelayed()
        {
            yield return new WaitForSeconds(1f);
            SceneController.Load(SceneId.GalaxyMap);
        }
    }
}
