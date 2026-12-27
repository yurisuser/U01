using _Project.Scripts.Core;
using _Project.Scripts.Core.Scene;
using _Project.Scripts.Selection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace _Project.Scripts.SystemMap
{
    // Общее управление двумя независимыми камерами. Каждая сцена задаёт собственные пределы.
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public abstract class StarSystemCamera : MonoBehaviour
    {
        [SerializeField] protected float minOrtho = 2f;
        [SerializeField] protected float maxOrtho = 100f;
        [SerializeField] private float zoomSpeed = 0.2f;
        [SerializeField] private float panSpeed = 0.7f;
        [SerializeField] private float doubleClickSeconds = 0.3f;
        [SerializeField] private float doubleClickPixels = 8f;
        [SerializeField] private SystemMapShipRenderer shipLayer;

        protected Camera View { get; private set; }
        protected SceneController Maps => GameBootstrap.Instance.Scenes;
        private double _lastClick = double.NegativeInfinity;
        private Vector2 _lastPoint;
        private int? _lastShip;
        private UIDocument[] _panels;

        protected virtual void Awake()
        {
            View = GetComponent<Camera>();
            View.orthographic = true;
            _panels = FindObjectsByType<UIDocument>(FindObjectsSortMode.None);
        }

        protected void CenterOn(Vector2 point) =>
            transform.position = new Vector3(point.x, point.y, transform.position.z);

        protected void OnDisable() => _lastClick = double.NegativeInfinity;

        protected void LateUpdate() => AlignToShip();

        // Камера следует за отображаемой моделью, включая промежуточные точки поворота.
        internal void AlignToShip()
        {
            if (GameBootstrap.Instance && Maps.TrackedShipId is int id &&
                shipLayer && shipLayer.TryGetPosition(id, out var point))
                CenterOn(point);
        }

        protected void Update()
        {
            var mouse = Mouse.current;
            if (mouse == null || !GameBootstrap.Instance || Maps.IsLoading) return;

            var cursor = mouse.position.ReadValue();
            if (mouse.leftButton.wasPressedThisFrame) HandleClick(cursor);

            float scroll = mouse.scroll.ReadValue().y;
            if (!Mathf.Approximately(scroll, 0f))
            {
                var before = View.ScreenToWorldPoint(cursor);
                var size = View.orthographicSize * Mathf.Exp(-scroll * zoomSpeed * Time.unscaledDeltaTime);
                View.orthographicSize = Mathf.Clamp(size, minOrtho, maxOrtho);
                if (!Maps.TrackedShipId.HasValue)
                    transform.position += before - View.ScreenToWorldPoint(cursor);
            }

            // Как на обзоре системы, перемещение зажатой правой или средней кнопкой.
            if (!mouse.rightButton.isPressed && !mouse.middleButton.isPressed) return;
            Vector2 delta = mouse.delta.ReadValue();
            if (delta == Vector2.zero) return;
            Maps.StopTracking();
            transform.position -= (Vector3)delta * (View.orthographicSize / 1000f * panSpeed);
        }

        protected void HandleClick(Vector2 cursor)
        {
            if (!View.pixelRect.Contains(cursor) || OverPanel(cursor))
            {
                _lastClick = double.NegativeInfinity;
                return;
            }

            // Положение корабля может измениться между двумя нажатиями.
            int? ship = ShipAt(cursor);
            double now = Time.unscaledTimeAsDouble;
            bool sameTarget = ship.HasValue ? _lastShip == ship :
                !_lastShip.HasValue && Vector2.Distance(cursor, _lastPoint) <= doubleClickPixels;
            if (sameTarget && now - _lastClick <= doubleClickSeconds)
            {
                _lastClick = double.NegativeInfinity;
                OnDoubleClick(View.ScreenToWorldPoint(cursor), ship);
                return;
            }
            _lastPoint = cursor;
            _lastShip = ship;
            _lastClick = now;
        }

        // Фоновый Canvas занимает весь экран. Проверяем только панели интерфейса.
        private bool OverPanel(Vector2 cursor)
        {
            cursor.y = Screen.height - cursor.y;
            foreach (var document in _panels)
            {
                if (!document || !document.isActiveAndEnabled) continue;
                var root = document.rootVisualElement;
                var panel = root?.panel;
                if (panel == null) continue;
                var hit = panel.Pick(RuntimePanelUtils.ScreenToPanel(panel, cursor));
                if (hit != null && hit != root && root.Contains(hit) && !hit.ClassListContains("vm-wrapper"))
                    return true;
            }
            return false;
        }

        private int? ShipAt(Vector2 cursor)
        {
            Physics.SyncTransforms();
            if (!Physics.Raycast(View.ScreenPointToRay(cursor), out var hit)) return null;
            var data = hit.collider.GetComponentInParent<SelectableData>();
            if (data && data.HasData && data.Uid.Type == EEntityType.Ship) return data.Uid.Id;
            return null;
        }

        protected abstract void OnDoubleClick(Vector2 point, int? ship);
    }
}
