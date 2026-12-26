using _Project.Scripts.Core.Scene;
using UnityEngine;

namespace _Project.Scripts.SystemMap
{
    public sealed class SystemMapCameraController : StarSystemCamera
    {
        public void Frame(float maxRadius)
        {
            View.orthographicSize = Mathf.Clamp(maxRadius * 1.2f, minOrtho, maxOrtho);
            CenterOn(Vector2.zero);
        }

        // Для диска планеты и пустого пространства сохраняем точку под курсором.
        protected override void OnDoubleClick(Vector2 point, int? ship) =>
            Maps.RequestMap(SceneId.MetricMap, point, ship);
    }
}
