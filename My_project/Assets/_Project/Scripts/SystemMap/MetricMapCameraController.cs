using _Project.Scripts.Core;
using _Project.Scripts.Core.Scene;
using _Project.Scripts.SystemMap;
using UnityEngine;

namespace _Project.Scripts.MetricMap
{
    // Камера крупного плана сохраняет ориентацию при поворотах корабля.
    public sealed class MetricMapCameraController : StarSystemCamera
    {
        // Каждый переход с обзора может указывать новую точку.
        private void OnEnable()
        {
            if (GameBootstrap.Instance) CenterOn(Maps.MetricCenter);
        }

        protected override void OnDoubleClick(Vector2 point, int? ship)
        {
            if (ship.HasValue) Maps.RequestMap(ESceneId.MetricMap, point, ship);
        }
    }
}
