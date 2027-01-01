using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.NPC.Individ;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Core
{
    // Одна последовательность полей для чтения и записи. Смена формата требует новой версии.
    internal sealed class TurnArchive : IDisposable
    {
        private readonly BinaryReader _reader;
        private readonly BinaryWriter _writer;
        private readonly Dictionary<int, Fraction> _owners = new();
        private readonly HashSet<int> _missingRecipes = new();
        private readonly Dictionary<int, Ship> _ships = new();
        private bool Reading => _reader != null;
        private int _version;
        private bool LegacyStation => _version < ThinkerConsts.ModularStationFormat;

        public TurnArchive(Stream stream, bool read)
        {
            if (read) _reader = new BinaryReader(stream, Encoding.UTF8, true);
            else _writer = new BinaryWriter(stream, Encoding.UTF8, true);
        }

        public void Dispose()
        {
            _reader?.Dispose();
            _writer?.Dispose();
        }

        private int I(int v) { if (Reading) return _reader.ReadInt32(); _writer.Write(v); return v; }
        private long L(long v) { if (Reading) return _reader.ReadInt64(); _writer.Write(v); return v; }
        private double D(double v) { if (Reading) return _reader.ReadDouble(); _writer.Write(v); return v; }
        private float F(float v) { if (Reading) return _reader.ReadSingle(); _writer.Write(v); return v; }
        private bool B(bool v) { if (Reading) return _reader.ReadBoolean(); _writer.Write(v); return v; }
        private string Text(string v)
        {
            if (!B(v != null)) return null;
            if (Reading) return _reader.ReadString();
            _writer.Write(v);
            return v;
        }

        private int Count(int n)
        {
            int value = I(n);
            if ((uint)value > ThinkerConsts.SaveCollectionLimit) throw new InvalidDataException("Размер коллекции");
            return value;
        }

        private T[] Sequence<T>(T[] data, Func<T,T> element)
        {
            if (!B(data != null)) return null;
            int n = Count(data?.Length ?? 0);
            if (Reading) data = new T[n];
            for (int i = 0; i < n; i++)
            {
                var value = element(data[i]);
                if (Reading) data[i] = value;
            }
            return data;
        }

        private void List<T>(List<T> data, Func<T,T> element)
        {
            int n = Count(data.Count);
            for (int i = 0; i < n; i++)
                if (Reading) data.Add(element(default));
                else element(data[i]);
        }

        private UID Id(UID v) => new((EEntityType)I((int)v.Type), I(v.Id));
        private Vector3 Point(Vector3 v) => new(F(v.x), F(v.y), F(v.z));
        private Quaternion Rotation(Quaternion v) => new(F(v.x), F(v.y), F(v.z), F(v.w));
        private ItemKey Key(ItemKey v) => new((EItemType)I((int)v.Type), I(v.Id));
        // В новом формате 0 означает свободную линию. Неизвестный ID остаётся у простаивающей линии.
        private int LineRecipeId(int current)
        {
            int id = _version >= ThinkerConsts.RecipeIdFormat ? I(current) : ReadLegacyRecipeId();
            if (id < 0) throw new InvalidDataException($"Некорректный ID рецепта {id}");
            if (Reading && id != 0 && !CATALOG.RecipesById.ContainsKey(id) && _missingRecipes.Add(id))
                UnityEngine.Debug.LogWarning($"В каталоге нет рецепта {id}. Линии с этим заданием приостановлены.");
            return id;
        }

        // В форматах 1–10 за ID записывалось полное описание. Читаем поля для выравнивания потока.
        private int ReadLegacyRecipeId()
        {
            if (!_reader.ReadBoolean()) return 0;
            Text(null); // Ключ.
            _reader.ReadInt32(); // Фракция.
            int id = _reader.ReadInt32();
            Text(null); // Название.
            Text(null); // Описание.
            _reader.ReadInt32(); // Тип.
            _reader.ReadInt32(); // Длительность.
            SkipStacks();
            SkipStacks();
            if (_version >= ThinkerConsts.RecipeRateFormat && _reader.ReadBoolean())
            {
                int count = Count(0);
                for (int i = 0; i < count; i++)
                {
                    _reader.ReadInt32();
                    _reader.ReadBoolean();
                }
            }
            return id;
        }

        // Старые входы и выходы пропускаем без создания массивов и объектов рецептов.
        private void SkipStacks()
        {
            if (!_reader.ReadBoolean()) return;
            int count = Count(0);
            for (int i = 0; i < count; i++)
            {
                Key(default);
                _reader.ReadInt32();
            }
        }

        // В форматах 3–6 хранился только ассортимент. Для них оставляем прежний открытый рынок.
        private StationTradeSettings TradeSettings(StationTradeSettings settings)
        {
            if (LegacyStation) return StationTradeSettings.Default;
            var goods = Sequence(settings?.Resale.ToArray(), Key);
            bool allow = _version < ThinkerConsts.StationTradeSettingsFormat
                ? IndustryTradeConstants.AllowExternalTradeByDefault : B(settings?.AllowExternalTrade ?? false);
            if (!Reading) return settings;
            if (allow == IndustryTradeConstants.AllowExternalTradeByDefault && (goods == null || goods.Length == 0))
                return StationTradeSettings.Default;
            return new StationTradeSettings(allow, goods ?? Array.Empty<ItemKey>());
        }

        public void Transfer(TurnSave save)
        {
            _version = I(ThinkerConsts.SaveFormat);
            if (_version > ThinkerConsts.SaveFormat || _version < ThinkerConsts.LegacySaveFormat)
                throw new InvalidDataException("Версия сохранения");
            save.Paused = B(save.Paused);
            save.Selected = I(save.Selected);
            save.Local = I(save.Local);
            save.Constellations = Sequence(save.Constellations, row => Sequence(row, I));
            if (_version < ThinkerConsts.TaskStackFormat) ReadLegacyInput(save);
            else save.Current = World(save.Current);
            save.Next = World(save.Next);
            save.Playback ??= new ShipTurnPlayback();
            save.Playback.Transfer(this);
            save.ActiveLocal = _version == ThinkerConsts.LegacySaveFormat ? save.Local : I(save.ActiveLocal);
            if (save.Current.Systems == null || save.Next.Systems == null ||
                save.Current.Systems.Length != save.Next.Systems.Length || save.Next.Turn != save.Current.Turn + 1 ||
                save.Local < -1 || save.Local >= save.Next.Systems.Length ||
                save.ActiveLocal < -1 || save.ActiveLocal >= save.Current.Systems.Length ||
                save.Selected < -1 || save.Selected >= save.Current.Systems.Length)
                throw new InvalidDataException("Неверная граница ходов");

            if (_version == ThinkerConsts.LegacySaveFormat) return;
            if (!Reading && (save.Current.Player == null) != (save.Next.Player == null))
                throw new InvalidDataException("Пилот отсутствует в одном из снимков");
            var pilot = Id(save.Current.Player?.PilotUid ?? default);
            if (pilot.Type != EEntityType.None || pilot.Id != 0)
            {
                TransferPlayer(save.Current, pilot);
                TransferPlayer(save.Next, pilot);
                int local = save.Current.Player.SystemIndex;
                if (local < 0 && save.Current.Player.InTransit) local = save.Next.Player.SystemIndex;
                if (save.Local != local)
                    throw new InvalidDataException("Запись движения не соответствует переходу пилота");
            }
            // Сохраняем формат 17. Список ID нужен только при работе с файлом.
            if (_version >= ThinkerConsts.KnownStationsFormat)
            {
                StationIds(save.Current);
                StationIds(save.Next);
            }
        }

        private void StationIds(WorldSnapshot world)
        {
            if (Reading)
            {
                var ids = new HashSet<int>();
                int count = Count(0);
                for (int i = 0; i < count; i++)
                    if (!ids.Add(I(0))) throw new InvalidDataException("Повтор ID станции на карте игрока");
                RestoreKnownStations(world, ids);
                return;
            }
            var known = new List<int>();
            foreach (var system in world.Systems)
            {
                if (system.Stations == null) continue;
                foreach (var station in system.Stations)
                    if (station.KnownToPlayer) known.Add(station.Uid.Id);
            }
            known.Sort();
            Count(known.Count);
            foreach (int id in known) I(id);
        }

        private static void RestoreKnownStations(WorldSnapshot world, HashSet<int> ids)
        {
            foreach (var system in world.Systems)
            {
                var stations = system.Stations;
                if (stations == null) continue;
                for (int i = 0; i < stations.Length; i++)
                    stations[i].KnownToPlayer = stations[i].Owner?.FractionType == EFractionTypes.Player ||
                        ids.Contains(stations[i].Uid.Id);
            }
        }

        // Проверяем только указанное место, не разыскивая корабль по всей галактике.
        private void TransferPlayer(WorldSnapshot world, UID pilot)
        {
            int shipId = I(world.Player?.ShipId ?? 0);
            int system = I(world.Player?.SystemIndex ?? -1);
            if (pilot.Type != EEntityType.Individ || pilot.Id <= 0 || shipId < 0 || system < -1 ||
                system >= world.Systems.Length || (shipId == 0 && system != -1) ||
                (!Reading && (world.Player.PilotUid.Type != pilot.Type || world.Player.PilotUid.Id != pilot.Id)))
                throw new InvalidDataException("Неверное положение пилота");

            if (Reading) world.Player = new PlayerLocation(pilot, shipId, system);
            if (shipId == 0) return;
            bool IsPlayerShip(Ship s) => s.Uid.Id == shipId && s.PilotUid.Type == pilot.Type &&
                s.PilotUid.Id == pilot.Id && s.IsActive;
            bool found = system >= 0
                ? world.Systems[system].Residents().Any(IsPlayerShip)
                : world.Transit.Any(entry => IsPlayerShip(entry.Ship));
            if (!found) throw new InvalidDataException("Корабль пилота отсутствует в указанном месте");
        }

        // В прежнем формате приказы и настройки располагались перед N. Переносим их один раз при чтении.
        private void ReadLegacyInput(TurnSave save)
        {
            var orders = new Dictionary<int, ShipOrder>();
            int count = Count(0);
            for (int i = 0; i < count; i++) orders.Add(I(0), Order(default));
            var trade = new Dictionary<int, StationTradeSettings>();
            int changes = _version >= ThinkerConsts.StationTradeSettingsFormat ? Count(0) : 0;
            for (int i = 0; i < changes; i++) trade.Add(I(0), TradeSettings(null));

            save.Current = World(null);
            if (count == 0 && changes == 0) return;
            foreach (var system in save.Current.Systems)
            {
                foreach (var ship in system.Residents())
                    if (orders.TryGetValue(ship.Uid.Id, out var order))
                        ShipDecisions.TryEdit(ship, save.Current.Turn, EOrderEdit.Replace, order);
                foreach (var station in system.Stations ?? Array.Empty<Station>())
                    if (trade.TryGetValue(station.Uid.Id, out var settings))
                        StationTradePlanner.ApplySettings(station, settings);
            }
        }

        private WorldSnapshot World(WorldSnapshot world)
        {
            // Ссылки по ID разделяются только внутри одного снимка.
            _owners.Clear();
            _ships.Clear();
            world ??= new();
            int turn = I(world.Turn);
            var systems = Sequence(world.Systems, SystemData);
            if (Reading) { world.Turn = turn; world.Systems = systems; }
            List(world.Transit, t => ContinuumTransit.Create(Vessel(t.Ship), I(t.FromSystemIndex),
                I(t.ToSystemIndex), I(t.RemainingTurns)));
            List(world.Events, e => new TurnEvent { Command = (ECommandType)I((int)e.Command), ShipId = I(e.ShipId),
                TargetId = I(e.TargetId), Position = Point(e.Position), Value = I(e.Value), Time = F(e.Time) });
            HashSet<int> legacyStations = null;
            if (_version >= ThinkerConsts.FreeTradeFormat)
            {
                int count = Count(world.Markets.Count);
                if (Reading)
                    for (int i = 0; i < count; i++)
                    {
                        int owner = I(0), station = I(0);
                        var report = Report(null);
                        // Старый отчёт игрока подтверждает знакомство, даже если его цены уже изменились.
                        if (_version < ThinkerConsts.KnownStationsFormat && _owners.TryGetValue(owner, out var faction) &&
                            faction.FractionType == EFractionTypes.Player)
                            (legacyStations ??= new()).Add(station);
                        else world.Markets.Add((owner, station), report);
                    }
                else foreach (var pair in world.Markets)
                {
                    I(pair.Key.owner);
                    I(pair.Key.station);
                    Report(pair.Value);
                }
            }
            if (Reading && _version < ThinkerConsts.KnownStationsFormat)
            {
                if (legacyStations != null) RestoreKnownStations(world, legacyStations);
                world.InitializeStationContacts();
            }
            return world;
        }

        private MarketReport Report(MarketReport report)
        {
            int turn = I(report?.Turn ?? 0);
            var buys = Sequence(report?.Buy, o => new OrderBy { Key = Key(o.Key), Price = OrderPrice(o.Price), Amount = I(o.Amount) });
            var sells = Sequence(report?.Sell, o => new OrderSell { Key = Key(o.Key), Price = OrderPrice(o.Price), Amount = I(o.Amount) });
            return Reading ? new MarketReport(turn, buys, sells) : report;
        }

        // До версии 12 цена заявки записывалась целыми кредитами, в том числе в старых сводках рынка.
        private int OrderPrice(int value)
        {
            int stored = I(value);
            return Reading && _version < ThinkerConsts.MoneyInCentsFormat
                ? checked(stored * EconomyConstants.CentsPerCredit) : stored;
        }

        private Fraction Owner(Fraction from)
        {
            if (!B(from != null)) return null;
            int id = I(from?.Id ?? 0);
            if (_owners.TryGetValue(id, out var existing)) return existing;
            var name = Text(from?.Name);
            int sector = I(from?.HomeSector ?? 0);
            int group = I(from?.HomeConstellationId ?? 0);
            var color = Text(from?.Color);
            var type = (EFractionTypes)I((int)(from?.FractionType ?? default));
            long money = L(from?.Money ?? 0);
            // У NPC в старом файле записан фиктивный предел. Пересчитываем только реальный кошелёк.
            if (Reading && type == EFractionTypes.Player && _version < ThinkerConsts.MoneyInCentsFormat)
                money = checked(money * EconomyConstants.CentsPerCredit);
            // Пропускаем прежний порог добычи после баланса игрока в форматах 4–9.
            if (Reading && type == EFractionTypes.Player && _version >= ThinkerConsts.LegacyMiningThresholdFormat &&
                _version < ThinkerConsts.UnrestrictedMiningFormat)
                _reader.ReadSingle();
            if (Reading) from = new Fraction(id, name, sector, group, color, type, money);
            _owners.Add(id, from);
            return from;
        }

        private StarSys SystemData(StarSys s)
        {
            s.Uid = Id(s.Uid);
            s.DisplayName = Text(s.DisplayName);
            s.links = Sequence(s.links, I);
            s.ConstellationId = I(s.ConstellationId);
            s.OwnerFrac = Owner(s.OwnerFrac);
            s.CustomName = Text(s.CustomName);
            s.GalaxyPosition = Point(s.GalaxyPosition);
            s.Star = Sun(s.Star);
            s.PlanetSysArr = Sequence(s.PlanetSysArr, Planets);
            s.IndividArr = Sequence(s.IndividArr, p => new Individ(Id(p.Id), Text(p.Name), I(p.FractionId),
                (ECurrentRole)I((int)p.CurrentRole), F(p.Intellect), F(p.Perception), F(p.Willpower), F(p.Physique)));
            s.Stations = Sequence(s.Stations, Port);
            if (!LegacyStation)
                s.Containers = Sequence(s.Containers, c => new CargoContainer { Position = Point(c.Position), Cargo = Hold(c.Cargo) });
            s.isHome = B(s.isHome);
            s.SecurityLevel = F(s.SecurityLevel);
            s.PlanetOrbits = Sequence(s.PlanetOrbits, I);
            s.OldX = F(s.OldX);
            s.OldY = F(s.OldY);
            s.DistanceToCenter = F(s.DistanceToCenter);
            s.State ??= new LocalSysRuntimeContext();
            List(s.State.Ships, Vessel);
            List(s.State.Signals, v => new DistressSignal { VictimId = I(v.VictimId), Point = Point(v.Point), Expires = I(v.Expires) });
            return s;
        }

        private Star Sun(Star s) => new()
        {
            Uid = Id(s.Uid), Name = Text(s.Name), OldX = F(s.OldX), OldY = F(s.OldY),
            type = (EStarType)I((int)s.type), size = (EStarSize)I((int)s.size),
            temperature = F(s.temperature), mass = F(s.mass), radius = F(s.radius), luminosity = F(s.luminosity),
            age = F(s.age), metallicity = F(s.metallicity), stability = F(s.stability)
        };

        private PlanetSys Planets(PlanetSys sys)
        {
            // В старых файлах за UID шла полная копия звезды. Читаем её до конца, имя игнорируем.
            sys.MotherStarUid = _version < ThinkerConsts.MotherStarUidFormat
                ? Sun(default).Uid
                : Id(sys.MotherStarUid);
            sys.OrbitIndex = I(sys.OrbitIndex);
            sys.OrbitPosition = F(sys.OrbitPosition);
            var p = sys.Planet;
            sys.Planet = new Planet
            {
                Uid = Id(p.Uid), Name = Text(p.Name), Mass = F(p.Mass), Type = (EPlanetType)I((int)p.Type),
                Atmosphere = F(p.Atmosphere), Radius = F(p.Radius), OrbitalDistance = F(p.OrbitalDistance),
                OrbitalPeriod = F(p.OrbitalPeriod), Temperature = F(p.Temperature), Gravity = F(p.Gravity),
                ResourceDeposits = Sequence(p.ResourceDeposits, Deposit), isHome = B(p.isHome),
                Population = _version >= ThinkerConsts.PopulationFormat ? L(p.Population) : 0
            };
            sys.Moons = Sequence(sys.Moons, m => new Moon
            {
                Uid = Id(m.Uid), Name = Text(m.Name), Type = (EMoonType)I((int)m.Type), Size = (EMoonSize)I((int)m.Size),
                OrbitIndex = I(m.OrbitIndex), Mass = F(m.Mass), Radius = F(m.Radius), OrbitDistance = F(m.OrbitDistance),
                OrbitPeriod = F(m.OrbitPeriod), Inclination = F(m.Inclination), Atmosphere = F(m.Atmosphere),
                Temperature = F(m.Temperature), Gravity = F(m.Gravity), isHome = B(m.isHome),
                ResourceDeposits = Sequence(m.ResourceDeposits, Deposit),
                Population = _version >= ThinkerConsts.PopulationFormat ? L(m.Population) : 0
            });
            return sys;
        }

        private ResourceDeposit Deposit(ResourceDeposit d) => new()
        {
            DepositId = I(d.DepositId), ResourceId = I(d.ResourceId),
            ResourcePurity = F(d.ResourcePurity), Availability = F(d.Availability),
            Abundance = _version >= ThinkerConsts.DepositAbundanceFormat ? F(d.Abundance) : DepositConstants.LegacyAbundance
        };

        private Station Port(Station s)
        {
            s.Uid = Id(s.Uid);
            s.Owner = Owner(s.Owner);
            s.Position = Point(s.Position);
            s.TypeKey = Text(s.TypeKey);
            s.PrefabKey = Text(s.PrefabKey);
            s.Hull = F(s.Hull);
            if (LegacyStation)
            {
                F(0); // Мощность и запас прежде принадлежали каркасу.
                F(0);
            }
            else
            {
                s.Frame = (EStationFrame)I((int)s.Frame);
                int planet = I(s.PlanetIndex ?? -1), moon = I(s.MoonIndex ?? -1);
                s.PlanetIndex = planet < 0 ? null : planet;
                s.MoonIndex = moon < 0 ? null : moon;
            }
            s.Modules = Sequence(s.Modules, m => Module(m, ref s));
            if (Reading) s.Storage = new StationStorage();
            if (LegacyStation) UpgradeStation(ref s);
            else Hold(s.Storage);
            if (!LegacyStation)
            {
                int count = Count(s.Storage.Shares.Count);
                if (Reading)
                {
                    var shares = new Dictionary<ECargoType, Dictionary<ItemKey, double>>();
                    for (int i = 0; i < count; i++)
                    {
                        var key = Key(default);
                        var category = StationStorage.Category(key);
                        if (!shares.TryGetValue(category, out var group)) shares.Add(category, group = new());
                        group.Add(key, D(0));
                    }
                    foreach (var group in shares)
                        if (!s.Storage.RestoreShares(group.Value)) throw new InvalidDataException("Доли склада");
                }
                else foreach (var pair in s.Storage.Shares) { Key(pair.Key); D(pair.Value); }
            }
            // Применяем прежние доли к актуальному ассортименту, как при смене задания.
            if (Reading && !StationFactory.TryConfigure(ref s, s.Modules))
                throw new InvalidDataException("Недопустимая комплектация станции");
            return s;
        }

        // В форматах 1 и 2 запасы находились непосредственно в модулях.
        private static void UpgradeStation(ref Station station)
        {
            var categories = new HashSet<ECargoType>();
            foreach (var module in station.Modules)
            {
                if (module.State is StorageModuleState old)
                {
                    foreach (var item in old.Cargo.Stock)
                    {
                        station.Storage.SetAmount(item.Key, checked(station.Storage.GetAmount(item.Key) + item.Value));
                        categories.Add(StationStorage.Category(item.Key));
                    }
                    module.State = null;
                }
                if (module.Data is IndustryModuleData line && line.Recipe is { Type: ERecipeType.Extraction } recipe)
                {
                    line.MiningCategory = StationStorage.Category(recipe.Outputs[0].Key);
                    categories.Add(line.MiningCategory.Value);
                }
            }
            var modules = new List<StationModule>(station.Modules);
            foreach (var module in station.Modules)
            {
                if (module.Type != EStationModuleType.Storage) continue;
                var category = categories.Count > 0 ? categories.First() : ECargoType.Solid;
                categories.Remove(category);
                int capacity = (module.Data as StorageModuleData)?.Capacity ?? 0;
                module.Data = new StorageModuleData { Category = category,
                    Capacity = Math.Max(station.Storage.UsedFor(category), capacity > 0 ? capacity : StationConsts.StorageCapacity) };
            }
            foreach (var category in categories)
                modules.Add(StationFactory.Store(category, Math.Max(StationConsts.StorageCapacity, station.Storage.UsedFor(category))));
            modules.Add(StationFactory.Module(EStationModuleType.Reactor));
            station.Modules = modules.ToArray();
        }

        // В прежних версиях применяем общий процент. В новых храним только настройки по отдельным товарам.
        private Dictionary<ItemKey, int> TradeTargets(Dictionary<ItemKey, int> settings)
        {
            if (_version < ThinkerConsts.TradeStockFormat) return null;
            int count = Count(settings?.Count ?? 0);
            if (count == 0) return null;
            if (!Reading)
            {
                foreach (var pair in settings) { Key(pair.Key); I(pair.Value); }
                return settings;
            }
            var result = new Dictionary<ItemKey, int>();
            for (int i = 0; i < count; i++)
            {
                var key = Key(default);
                int percent = I(0);
                if (key.IsEmpty || percent < 0 || percent > IndustryTradeConstants.FullPercent || !result.TryAdd(key, percent))
                    throw new InvalidDataException("Недопустимый целевой запас товара");
            }
            return result;
        }

        private StationModule Module(StationModule source, ref Station station)
        {
            if (!B(source != null)) return null;
            var type = (EStationModuleType)I((int)(source?.Type ?? default));
            var level = I(source?.Level ?? 0);
            int power = LegacyStation ? StationConsts.ModulePower : I(source?.Power ?? 0);
            bool data = B(source?.Data != null), state = B(source?.State != null);
            var result = Reading ? new StationModule { Type = type, Level = level, Power = power } : source;
            if (data)
            {
                IStationModuleData definition;
                switch (type)
                {
                    case EStationModuleType.Dock:
                        var dock = source?.Data as DockModuleData;
                        if (_version < ThinkerConsts.StationStateFormat) I(0); // Прежний лимит мест.
                        definition = new DockModuleData { DockingRange = F(dock?.DockingRange ?? 0),
                            Anchors = Sequence(dock?.Anchors, Point) };
                        break;
                    case EStationModuleType.Storage:
                        var store = source?.Data as StorageModuleData;
                        definition = new StorageModuleData { Capacity = I(store?.Capacity ?? 0),
                            Category = LegacyStation ? ECargoType.Solid : (ECargoType)I((int)(store?.Category ?? default)) };
                        break;
                    case EStationModuleType.Trade:
                        var trade = source?.Data as TradeModuleData;
                        definition = new TradeModuleData { PriceBuyMultiplier = F(trade?.PriceBuyMultiplier ?? 0),
                            PriceSellMultiplier = F(trade?.PriceSellMultiplier ?? 0),
                            Settings = TradeSettings(trade?.Settings),
                            StockTargetPercent = TradeTargets(trade?.StockTargetPercent) };
                        break;
                    case EStationModuleType.Industry:
                        var line = source?.Data as IndustryModuleData;
                        definition = new IndustryModuleData
                        {
                            MiningCategory = !LegacyStation && B(line?.MiningCategory != null) ? (ECargoType)I((int)(line?.MiningCategory ?? default)) : null,
                            RecipeId = LineRecipeId(line?.RecipeId ?? 0)
                        };
                        break;
                    default: throw new InvalidDataException(type.ToString());
                }
                if (Reading) result.Data = definition;
            }
            if (!state) return result;
            IStationModuleState value;
            switch (type)
            {
                case EStationModuleType.Dock:
                    var berth = source?.State as DockModuleState ?? new DockModuleState();
                    if (_version < ThinkerConsts.StationStateFormat)
                    {
                        // Фактический состав дока всегда хранится в DockedShips.
                        int occupied = Count(0);
                        for (int i = 0; i < occupied; i++) Id(default);
                        int waiting = Count(0);
                        for (int i = 0; i < waiting; i++) Id(default);
                    }
                    List(berth.DockedShips, Vessel);
                    value = berth;
                    break;
                case EStationModuleType.Trade:
                    var orders = source?.State as TradeModuleState ?? new TradeModuleState();
                    int buys = Count(orders.OrdersBuy.Count);
                    if (Reading)
                        for (int i = 0; i < buys; i++)
                        {
                            var key = Key(default);
                            var order = new OrderBy { Key = key, Price = OrderPrice(0), Amount = I(0) };
                            if (_version < ThinkerConsts.StationStateFormat && order.Amount == 0) continue;
                            orders.OrdersBuy.Add(key, order);
                        }
                    else foreach (var pair in orders.OrdersBuy) { Key(pair.Key); OrderPrice(pair.Value.Price); I(pair.Value.Amount); }
                    int sells = Count(orders.OrdersSell.Count);
                    if (Reading)
                        for (int i = 0; i < sells; i++)
                        {
                            var key = Key(default);
                            var order = new OrderSell { Key = key, Price = OrderPrice(0), Amount = I(0) };
                            // В старых файлах оставались пустые заявки с предыдущей ценой.
                            if (_version < ThinkerConsts.StationStateFormat && order.Amount == 0) continue;
                            orders.OrdersSell.Add(key, order);
                        }
                    else foreach (var pair in orders.OrdersSell) { Key(pair.Key); OrderPrice(pair.Value.Price); I(pair.Value.Amount); }
                    value = orders;
                    break;
                case EStationModuleType.Storage:
                    value = new StorageModuleState { Cargo = Hold((source?.State as StorageModuleState)?.Cargo) };
                    break;
                case EStationModuleType.Industry:
                    var industry = source?.State as IndustryModuleState;
                    var resourceId = I(industry?.ResourceId ?? 0);
                    var depositId = I(industry?.DepositId ?? 0);
                    if (LegacyStation)
                    {
                        int planet = I(0), moon = I(0);
                        if (planet >= 0) station.PlanetIndex = planet;
                        if (moon >= 0) station.MoonIndex = moon;
                    }
                    value = new IndustryModuleState
                    {
                        ResourceId = resourceId, DepositId = depositId,
                        Remainder = LegacyStation ? 0 : D(industry?.Remainder ?? 0),
                        ProcessedUnits = _version >= ThinkerConsts.RecipeRateFormat ? L(industry?.ProcessedUnits ?? 0) : 0,
                        ProducedUnits = _version >= ThinkerConsts.RecipeRateFormat ? L(industry?.ProducedUnits ?? 0) : 0,
                        LastProductionTurn = I(industry?.LastProductionTurn ?? 0), ProductionProgressTurns = I(industry?.ProductionProgressTurns ?? 0),
                        BlockedTurns = _version >= ThinkerConsts.OutputDispatchFormat ? I(industry?.BlockedTurns ?? 0) : 0
                    };
                    break;
                default: throw new InvalidDataException(type.ToString());
            }
            if (Reading) result.State = value;
            return result;
        }

        private Cargo Hold(Cargo cargo)
        {
            int capacity = I(cargo?.Capacity ?? 0);
            int n = Count(cargo?.Stock.Count ?? 0);
            if (Reading)
            {
                cargo ??= new Cargo(capacity);
                for (int i = 0; i < n; i++) cargo.SetAmount(Key(default), I(0));
            }
            else foreach (var pair in cargo.Stock) { Key(pair.Key); I(pair.Value); }
            return cargo;
        }

        private Ship Vessel(Ship ship)
        {
            var id = Id(ship?.Uid ?? default);
            if (_ships.TryGetValue(id.Id, out var existing)) return existing;
            var pilot = Id(ship?.PilotUid ?? default);
            var maker = Owner(ship?.MakerFraction);
            var owner = Owner(ship?.Owner);
            var type = (EShipType)I((int)(ship?.Type ?? default));
            var position = Point(ship?.Position ?? default);
            var rotation = Rotation(ship?.Rotation ?? default);
            var stats = ship?.Stats ?? default;
            int hp = I(stats.Hp);
            float warp = F(stats.WarpSpeed), metric = F(stats.MetricSpeed), agility = F(stats.Agility);
            bool active = B(ship?.IsActive ?? false);
            float acceleration = F(stats.Acceleration), size = F(ship?.PrefabSize ?? 0);
            string prefab = Text(ship?.PrefabKey);
            var cargo = Hold(ship?.Cargo);
            var speed = F(ship?.CurrentSpeed ?? 0);
            var travel = Warp(ship?.Warp ?? default);
            var work = Work(ship?.Work ?? default);
            var equipment = Equipment(ship?.Equipment ?? default);
            if (Reading)
                ship = new Ship(id, pilot, maker, type, position, rotation, hp, warp, metric, agility, active,
                    acceleration, size, prefab, cargo.Capacity)
                {
                    Owner = owner, Cargo = cargo, CurrentSpeed = speed, Warp = travel, Work = work, Equipment = equipment
                };
            Deadlines(ship.Threats);
            if (_version >= ThinkerConsts.LocalOutlawFormat) Deadlines(ship.OutlawUntil);
            _ships.Add(id.Id, ship);
            return ship;
        }

        // Оба срока записываются парами «ID — последний ход», но у каждой таблицы свои ключи.
        private void Deadlines(Dictionary<int, int> entries)
        {
            int count = Count(entries.Count);
            if (Reading)
                for (int i = 0; i < count; i++) entries.Add(I(0), I(0));
            else foreach (var pair in entries) { I(pair.Key); I(pair.Value); }
        }

        private ShipWarpState Warp(ShipWarpState w) => new()
        {
            Phase = (EShipWarpPhase)I((int)w.Phase), HasWarpDestination = B(w.HasWarpDestination),
            WarpDestination = Point(w.WarpDestination), LockedDirection = Point(w.LockedDirection),
            RemainingTurns = I(w.RemainingTurns)
        };

        private InstalledEquip Equipment(InstalledEquip e)
        {
            e.WeaponSlotsCount = checked((byte)I(e.WeaponSlotsCount));
            if (e.WeaponSlotsCount > InstalledEquip.MaxWeaponSlots) throw new InvalidDataException("Слоты");
            for (int i = 0; i < InstalledEquip.MaxWeaponSlots; i++) e.SetWeaponSlot(i, Slot(e.GetWeaponSlot(i)));
            e.Shield = Slot(e.Shield);
            e.Scanner = Slot(e.Scanner);
            e.Engine = Slot(e.Engine);
            return e;
        }

        private EquipSlot Slot(EquipSlot slot) => new()
        {
            Type = (EItemType)I((int)slot.Type), Id = I(slot.Id),
            Weapon = new WeaponEntity { Damage = F(slot.Weapon.Damage), Range = F(slot.Weapon.Range), Rate = I(slot.Weapon.Rate) },
            Engine = new EngineEntity { MaxSpeed = F(slot.Engine.MaxSpeed), Acceleration = F(slot.Engine.Acceleration), Agility = F(slot.Engine.Agility) },
            Shield = new ShieldEntity { Radius = F(slot.Shield.Radius), Volume = F(slot.Shield.Volume), Regen = F(slot.Shield.Regen) },
            Scanner = new ScannerEntity { Radius = F(slot.Scanner.Radius) }
        };

        private ShipWork Work(ShipWork w)
        {
            var work = new ShipWork
            {
                Behavior = (EShipBehavior)I((int)w.Behavior), SupervisorId = I(w.SupervisorId), Mission = Frame(w.Mission),
                Escape = Frame(w.Escape), RetryAt = I(w.RetryAt), AttackedOn = I(w.AttackedOn), AttackerId = I(w.AttackerId),
                CompletedOn = I(w.CompletedOn), EscapedOn = I(w.EscapedOn)
            };
            if (_version < ThinkerConsts.LocalOutlawFormat) I(0); // В старом сроке нет места нарушения.
            work.Failure = Text(w.Failure);
            if (_version >= ThinkerConsts.FreeTradeFormat && work.Behavior == EShipBehavior.Trade)
            {
                if (B(w.TradeCenter.HasValue)) work.TradeCenter = I(w.TradeCenter.GetValueOrDefault());
                work.TradeRadius = I(w.TradeRadius);
            }
            if (_version >= ThinkerConsts.TaskStackFormat)
            {
                // На диске задачи идут от верхней к нижней. Собираем хвост без рекурсии.
                int count = 0;
                for (var item = w.Suspended; item != null; item = item.Next) count++;
                count = Count(count);
                if (Reading && count > 0)
                {
                    var frames = new TaskFrame[count];
                    for (int i = 0; i < count; i++) frames[i] = Frame(default);
                    for (int i = count - 1; i >= 0; i--) work.Suspended = new SuspendedTask(frames[i], work.Suspended);
                }
                else if (!Reading)
                    for (var item = w.Suspended; item != null; item = item.Next) Frame(item.Frame);
            }
            return work;
        }

        private TaskFrame Frame(TaskFrame frame)
        {
            var c = frame.Command;
            var order = Order(frame.Order);
            int step = 0;
            if (order.IsRoute)
            {
                if (Reading) step = RouteProgram.Resolve(Text(null), order);
                else Text(RouteProgram.Name(frame.Step, order));
            }
            var command = new ShipCommand
            {
                Type = (ECommandType)I((int)c.Type), Status = (ECommandStatus)I((int)c.Status), Target = I(c.Target),
                Point = Point(c.Point), Reason = Text(c.Reason), Available = I(c.Available)
            };
            // У прежних версий остаётся исходный статус. Восстанавливать сумму по текущей цене нельзя.
            if (_version >= ThinkerConsts.TradeResultFormat && (command.Type is ECommandType.Buy or ECommandType.Sell))
            {
                command.TradeAmount = I(c.TradeAmount);
                command.TradeTotalCents = L(c.TradeTotalCents);
            }
            if (_version < ThinkerConsts.StationStateFormat) B(false); // Прежний признак покупки после стыковки.
            // По старому приказу нельзя отличить автоматическую погоню от прямой атаки.
            var rule = _version >= ThinkerConsts.AttackRuleFormat && order.Type == EOrderType.Attack
                ? (EAttackRule)I((int)frame.AttackRule) : EAttackRule.None;
            bool resistance = rule != EAttackRule.None && B(frame.ArmedResistance);
            bool starting = _version >= ThinkerConsts.TaskStackFormat && B(frame.Starting);
            return new TaskFrame { Order = order, AttackRule = rule, ArmedResistance = resistance,
                Step = step, Command = command, Starting = starting };
        }

        private ShipOrder Order(ShipOrder o) => new()
        {
            Type = (EOrderType)I((int)o.Type), TargetId = I(o.TargetId), DestinationId = I(o.DestinationId),
            TargetSystem = I(o.TargetSystem), Point = Point(o.Point), Goods = Key(o.Goods), Amount = I(o.Amount),
            LoadFromHome = _version >= ThinkerConsts.OutputDispatchFormat && B(o.LoadFromHome)
        };

        internal void Playback(ref int count, int[] ends, List<(Ship source, Vector3 position, Quaternion rotation)> poses)
        {
            count = Count(count);
            if (count > ends.Length) throw new InvalidDataException("Размер записи движения");
            for (int i = 0; i < count; i++) ends[i] = Count(ends[i]);
            List(poses, p => (Vessel(p.source), Point(p.position), Rotation(p.rotation)));
            for (int i = 0; i < count; i++)
                if (ends[i] > poses.Count || i > 0 && ends[i] < ends[i - 1])
                    throw new InvalidDataException("Границы траектории");
        }
    }
}
