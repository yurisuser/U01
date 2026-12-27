using _Project.Scripts.Core;
using _Project.Scripts.Core.Scene;
using _Project.Scripts.SystemMap;
using UnityEngine;
using UnityEngine.InputSystem;

namespace _Project.Scripts.MetricMap
{
    // Крупный план использует собственные слои сцены и готовую запись той же системы.
    [DisallowMultipleComponent]
    public sealed class MetricMapRenderer : MonoBehaviour
    {
        [SerializeField] private SystemMapGeoRenderer geoLayer;
        [SerializeField] private SystemMapShipRenderer shipLayer;
        [SerializeField] private SystemMapStationRenderer stationLayer;

        [Header("Масштаб небесных тел")]
        [SerializeField] private float starScale = 1f;
        [SerializeField] private float planetScale = 1f;
        [SerializeField] private float moonScale = 1f;
        private bool _refreshGeometry;
        private GameBootstrap _core;

        // Создаём модели скрытой сцены при входе в систему. Подписки действуют только во время показа.
        internal void Prepare()
        {
            _core = GameBootstrap.Instance;
            geoLayer.Init(transform);
            shipLayer.Init(transform);
            stationLayer.Init(transform);
            _refreshGeometry = true;
            Render();
        }

        private void OnEnable()
        {
            if (!_core) return;
            _core.Input.Subscribe(Key.Escape, OnEscPressed);
            GameBootstrap.GameState.StateChanged += Render;
            Render();
        }

        private void OnDisable()
        {
            if (!_core) return;
            GameBootstrap.GameState.StateChanged -= Render;
            _core.Input.Unsubscribe(Key.Escape, OnEscPressed);
        }

        private void OnEscPressed() => _core.Scenes.RequestMap(ESceneId.SystemMap);

        private void OnValidate() => _refreshGeometry = true;

        private void Update() => Render();

        private void Render()
        {
            if (!_core || GameBootstrap.GameState.GetSelectedSystem() is not { } system) return;

            // Приближение камеры и размеры моделей не меняют координаты орбит.
            if (_refreshGeometry)
            {
                geoLayer.SetScaleOverrides(starScale, planetScale, moonScale, 1f, 1f);
                geoLayer.Render(system);
                _refreshGeometry = false;
            }
            stationLayer.Render(system);
            shipLayer.Render(system);
        }
    }
}
