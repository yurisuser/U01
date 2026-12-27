using System; // для Serializable
using _Project.Items; // для EItemType

namespace _Project.Scripts.Ships
{
    [Serializable]
    public struct EquipSlot // установленное оборудование (один слот)
    {
        public EItemType Type;   // тип предмета
        public int Id;          // идентификатор из каталога
        public WeaponEntity Weapon;   // данные оружия
        public EngineEntity Engine;   // данные двигателя
        public ShieldEntity Shield;   // данные щита
        public ScannerEntity Scanner; // данные сканера

        public bool IsEmpty => Type == EItemType.None; // true, если слот пуст
    }
}
