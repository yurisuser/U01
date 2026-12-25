using _Project.DataAccess;
using _Project.Scripts.Core;
using _Project.Scripts.NPC.Fraction;
using UnityEngine;

namespace _Project.Scripts.Ships
{
    /// <summary>Фабрика создания кораблей из каталога.</summary>
    public static class ShipCreator
    {
        /// <summary>Создаёт корабль указанной фракции и пилота, подбирая шаблон из каталога.</summary>
        public static Ship CreateShip(Fraction frac, UID pilotUid, EShipType? role = null)
        {
            var catalog = ShipCatalogReader.GetRandomShip();
            var shipType = role ?? ResolveShipType(in catalog);

            var ship = new Ship(
                UIDService.Create(EntityType.Ship),
                pilotUid,
                frac,
                shipType,
                GetPosition(),
                GetRotation(),
                catalog.Hp,
                catalog.WarpSpeed,
                catalog.MetricSpeed,
                catalog.Agility,
                GetIsActive(),
                catalog.Acceleration,
                catalog.PrefabSize,
                catalog.PrefabName,
                catalog.CargoSize
            );
            ship.Equipment = EquipService.BuildEquip(in catalog, 50); // тестовый уровень качества
            return ship;
        }

        private static Vector3 GetPosition()      // возвращает мировую позицию
        {
            return Vector3.zero;
        }

        private static Quaternion GetRotation()   // возвращает ориентацию корабля
        {
            return Quaternion.identity;
        }

        private static bool GetIsActive()         // возвращает флаг активности
        {
            return true;
        }

        private static EShipType ResolveShipType(in CatalogShip ship)
        {
            if (ship.WeaponSlots <= 0 || ship.Key.Contains("transport"))
                return EShipType.Transport;
            return EShipType.Fighter;
        }
    }
}
