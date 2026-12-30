using System;
using System.Collections.Generic;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Const;

namespace _Project.Scripts.Stations
{
    // Один запас станции. Категории разделяют вместимость, модули только добавляют места.
    public sealed class StationStorage : Cargo
    {
        private static readonly int CategoryCount = Enum.GetValues(typeof(ECargoType)).Length;
        private readonly int[] _capacity = new int[CategoryCount];
        private readonly Dictionary<ItemKey, double> _shares = new();
        private readonly Dictionary<ItemKey, int> _limits = new();
        internal IReadOnlyDictionary<ItemKey, double> Shares => _shares;
        internal Dictionary<ItemKey, double>.KeyCollection AssignedGoods => _shares.Keys;

        public static ECargoType Category(ItemKey key) =>
            key.Type == EItemType.Item && CATALOG.ItemsById.TryGetValue(key.Id, out var item)
                ? item.CargoType : ECargoType.Solid;

        public int CapacityFor(ECargoType category) => _capacity[(int)category];

        public int UsedFor(ECargoType category)
        {
            int amount = 0;
            var entries = StockEntries();
            while (entries.MoveNext())
                if (Category(entries.Current.Key) == category) amount += entries.Current.Value;
            return amount;
        }

        public int Limit(ItemKey key) => _limits.TryGetValue(key, out int limit) ? limit : CapacityFor(Category(key));

        public int FreeFor(ItemKey key)
        {
            var category = Category(key);
            return Math.Max(0, Math.Min(Limit(key) - GetAmount(key), CapacityFor(category) - UsedFor(category)));
        }

        public override bool CanAdd(ItemKey key, int amount) =>
            !key.IsEmpty && amount >= 0 && amount <= FreeFor(key);

        // Пересчёт выполняется только при смене комплектации, рецепта или ассортимента.
        internal Dictionary<ItemKey, double>.KeyCollection Configure(StationModule[] modules)
        {
            Array.Clear(_capacity, 0, _capacity.Length);
            Capacity = 0;
            var goods = new HashSet<ItemKey>();
            foreach (var module in modules)
            {
                if (module.Data is StorageModuleData store)
                {
                    _capacity[(int)store.Category] = checked(_capacity[(int)store.Category] + store.Capacity);
                    Capacity = checked(Capacity + store.Capacity);
                }
                if (module.Data is IndustryModuleData industry && industry.Recipe is { } recipe)
                {
                    AddGoods(goods, recipe.Inputs);
                    AddGoods(goods, recipe.Outputs);
                }
                if (module.Data is TradeModuleData trade)
                    foreach (var key in trade.Settings.Resale) if (!key.IsEmpty) goods.Add(key);
            }

            var previous = new Dictionary<ItemKey, double>(_shares);
            _shares.Clear();
            _limits.Clear();
            for (int i = 0; i < _capacity.Length; i++)
            {
                var category = (ECargoType)i;
                int count = 0, kept = 0;
                double total = 0;
                foreach (var key in goods)
                {
                    if (Category(key) != category) continue;
                    count++;
                    if (!previous.TryGetValue(key, out var part)) continue;
                    total += part;
                    kept++;
                }
                if (count == 0) continue;
                foreach (var key in goods)
                {
                    if (Category(key) != category) continue;
                    _shares[key] = total > 0 && previous.TryGetValue(key, out var part)
                        ? part / total * kept / count : 1d / count;
                }
                Allocate(category);
            }
            return previous.Keys;
        }

        private static void AddGoods(HashSet<ItemKey> goods, ItemStack[] stacks)
        {
            if (stacks == null) return;
            foreach (var stack in stacks)
                if (!stack.Key.IsEmpty && stack.Quantity > 0) goods.Add(stack.Key);
        }

        // Для каждой категории сумма долей равна единице с учётом погрешности округления.
        private static bool ValidShares(IReadOnlyDictionary<ItemKey, double> shares, out double sum)
        {
            sum = 0;
            if (shares == null || shares.Count == 0) return false;
            foreach (var pair in shares)
            {
                if (pair.Key.IsEmpty || !(pair.Value >= 0 && pair.Value <= 1)) return false;
                sum += pair.Value;
            }
            return Math.Abs(sum - 1) <= StationConsts.ShareSumTolerance;
        }

        // При загрузке набор товаров мог измениться. Configure сохранит пропорции оставшихся товаров.
        internal bool RestoreShares(IReadOnlyDictionary<ItemKey, double> shares)
        {
            if (!ValidShares(shares, out _)) return false;
            foreach (var pair in shares) _shares.Add(pair.Key, pair.Value);
            return true;
        }

        // При ручной настройке все доли одной категории подтверждаются вместе.
        internal bool SetShares(ECargoType category, IReadOnlyDictionary<ItemKey, double> shares)
        {
            if (!ValidShares(shares, out double sum)) return false;
            int count = 0;
            foreach (var pair in _shares)
            {
                if (Category(pair.Key) != category) continue;
                if (!shares.ContainsKey(pair.Key)) return false;
                count++;
            }
            if (count != shares.Count) return false;
            foreach (var pair in shares) _shares[pair.Key] = pair.Value / sum;
            Allocate(category);
            return true;
        }

        // Округление не меняет исходные пропорции при повторном расширении склада.
        private void Allocate(ECargoType category)
        {
            int capacity = CapacityFor(category), rest = capacity;
            var keys = new List<ItemKey>();
            foreach (var pair in _shares)
            {
                if (Category(pair.Key) != category) continue;
                int limit = (int)Math.Floor(pair.Value * capacity);
                rest -= limit;
                _limits[pair.Key] = limit;
                keys.Add(pair.Key);
            }
            if (rest <= 0) return;
            keys.Sort((a,b) =>
            {
                int order = (_shares[b] * capacity - _limits[b]).CompareTo(_shares[a] * capacity - _limits[a]);
                return order != 0 ? order : CompareKeys(a,b);
            });
            for (int i = 0; i < rest; i++) _limits[keys[i]]++;
        }

        private static int CompareKeys(ItemKey a, ItemKey b) =>
            a.Type == b.Type ? a.Id.CompareTo(b.Id) : a.Type.CompareTo(b.Type);

        // Сбрасываем только физический избыток после подтверждения всей сборки.
        internal Cargo RemoveOverflow()
        {
            Cargo result = null;
            for (int i = 0; i < _capacity.Length; i++)
            {
                int used = UsedFor((ECargoType)i), excess = used - _capacity[i];
                if (excess <= 0) continue;
                result ??= new Cargo();
                var keys = new List<ItemKey>();
                int rest = excess;
                foreach (var pair in Stock)
                {
                    if ((int)Category(pair.Key) != i) continue;
                    keys.Add(pair.Key);
                    int amount = (int)((long)pair.Value * excess / used);
                    result.Add(pair.Key, amount);
                    rest -= amount;
                }
                keys.Sort((a,b) =>
                {
                    int order = ((long)GetAmount(b)*excess % used).CompareTo((long)GetAmount(a)*excess % used);
                    if (order == 0) order = GetAmount(b).CompareTo(GetAmount(a));
                    return order != 0 ? order : CompareKeys(a,b);
                });
                for (int j = 0; j < rest; j++) result.Add(keys[j], 1);
                foreach (var key in keys) Remove(key, result.GetAmount(key));
            }
            return result;
        }

        internal void CopyFrom(StationStorage source)
        {
            base.CopyFrom(source);
            Array.Copy(source._capacity, _capacity, _capacity.Length);
            _shares.Clear();
            _limits.Clear();
            foreach (var p in source._shares) _shares.Add(p.Key, p.Value);
            foreach (var p in source._limits) _limits.Add(p.Key, p.Value);
        }
    }
}
