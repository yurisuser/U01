using _Project.Scripts.Core;
using _Project.Scripts.Core.Scene;
using UnityEngine;

namespace _Project.Scripts.SystemMap
{
    public sealed class SystemMapCameraController : StarSystemCamera
    {
        private int _system = -1;
        private Vector3 _startPosition;
        private float _startSize;

        protected override void Awake()
        {
            base.Awake();
            _startPosition = transform.position;
            _startSize = View.orthographicSize;
        }

        // Зум и сдвиг сохраняются при смене масштаба, но не переносятся в другую систему.
        private void OnEnable()
        {
            int selected = GameBootstrap.GameState.SelectedSystemIndex;
            if (_system == selected) return;
            _system = selected;
            transform.position = _startPosition;
            View.orthographicSize = _startSize;
        }

        public void Frame(float maxRadius)
        {
            View.orthographicSize = Mathf.Clamp(maxRadius * 1.2f, minOrtho, maxOrtho);
            CenterOn(Vector2.zero);
        }

        // Для диска планеты и пустого пространства сохраняем точку под курсором.
        protected override void OnDoubleClick(Vector2 point, int? ship) =>
            Maps.RequestMap(ESceneId.MetricMap, point, ship);
    }
}
