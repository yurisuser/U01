using System;
using System.IO;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.Const;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Stations;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;
using _Project.Scripts.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace _Project.Scripts.Editor
{
    // Проверяем задержку расчёта без зависимости от частоты кадров редактора.
    public sealed class TurnControllerVerification : ITurnCalculation
    {
        private bool _ready;
        private int _completed;
        private int _started;
        private int _target;

        public int PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local, ShipTurnPlayback playback)
        {
            target.Turn = source.Turn + 1;
            target.Systems = Array.Empty<StarSys>();
            _started++;
            _target = target.Turn;
            return local;
        }

        public bool TryCompleteTurn()
        {
            if (!_ready) return false;
            _completed++;
            return true;
        }

        [MenuItem("Tools/Tests/Verify Turn Controller")]
        public static void Run()
        {
            _Project.DataAccess.CatalogPreloader.PreloadAll();
            VerifyBoundary();
            VerifyPausedCalculation();
            VerifyFinishedTask();
            VerifyRemoteJump();
            VerifyStack();
            VerifyFile();
            VerifyLegacySave("StationV1.bytes");
            VerifyLegacySave("StationV2.bytes");
            VerifyLegacySave("StationV3.bytes", playerStation: true);
            VerifyLegacySave("StationV4.bytes", playerStation: true);
            VerifyLegacySave("StationV5.bytes", playerStation: true, docked: true);
            VerifyLegacySave("StationV6.bytes", playerStation: true, docked: true);
            VerifyMotherStar();
            VerifyLegacyPurchase();
            VerifyPlayerTransit();
            VerifyOrders(1);
            VerifyOrders(2);
            ThinkerVerification.Run();
            Debug.Log("TURN_VERIFICATION_PASS");
        }

        // В файле версии 18 копия на орбите сохранила старое имя SAO-7777 в обоих снимках.
        private static void VerifyMotherStar()
        {
            using var old = File.OpenRead(Path.Combine(Application.dataPath, VerificationConsts.SaveFixtures, "MotherStarV18.bytes"));
            var save = Read(old);
            using var current = new MemoryStream();
            save.Write(current);
            Check(current.Length < old.Length, "В архиве осталась полная копия материнской звезды");
            current.Position = 0;
            Read(current);

            // Старый архив не задаёт население. В новой записи проверяем оба снимка и числа больше Int32.
            ref var body = ref save.Current.Systems[0].PlanetSysArr[0];
            Check(body.Planet.Population == 0 && body.Moons[0].Population == 0, "Жители добавлены при чтении старого мира");
            body.Planet.Population = SettlementRules.MaximumPopulationMillions * SettlementRules.Million;
            save.Next.Systems[0].PlanetSysArr[0].Moons[0].Population = SettlementRules.MinimumColonyPopulation;
            using var populated = new MemoryStream();
            save.Write(populated);
            populated.Position = 0;
            var restored = Read(populated);
            Check(restored.Current.Systems[0].PlanetSysArr[0].Planet.Population == body.Planet.Population &&
                restored.Next.Systems[0].PlanetSysArr[0].Moons[0].Population == SettlementRules.MinimumColonyPopulation,
                "После загрузки изменилось население планеты или луны");

            static TurnSave Read(Stream stream)
            {
                var result = TurnSave.Read(stream);
                Check(stream.Position == stream.Length, "Нарушена граница записи планетной системы");
                Verify(result.Current.Systems[0], "First");
                Verify(result.Next.Systems[0], "Second");
                return result;
            }

            static void Verify(StarSys system, string name)
            {
                var body = system.PlanetSysArr[0];
                Check(body.MotherStarUid.Equals(system.Star.Uid) && system.Star.Name == name &&
                    body.OrbitIndex == 3 && body.Planet.Name == "First b" && body.Moons[0].Name == "First b 1",
                    $"Неверная связь планеты со звездой {name}");
            }
        }

        private static void VerifyBoundary()
        {
            var state = new GameStateService();
            var calculation = new TurnControllerVerification();
            bool mapReady = false;
            var turns = new TurnController(state, calculation, 1, viewReady: _ => mapReady);
            state.SetRequestedRunMode(ERunMode.Auto);
            turns.Tick(5);
            Check(state.TurnProgress == 1 && calculation._completed == 0 && !state.AtBoundary, "Ожидание");
            calculation._ready = true;
            // Имитируем задержку загрузки карты.
            turns.Tick(5);
            turns.Tick(5);
            Check(state.AtBoundary && state.CurrentTurnNumber == 0 && calculation._completed == 1 &&
                calculation._started == 1 && calculation._target == 1 && state.RequestedRunMode == ERunMode.Auto, "Ход ушёл вперёд при загрузке");
            mapReady = true;
            turns.Tick(5);
            Check(state.TurnProgress == 0 && state.CurrentTurnNumber == 1 && calculation._target == 2, "Публикация");
            state.SetRequestedRunMode(ERunMode.Paused);
            turns.Tick(0.5);
            Check(state.TurnProgress == 0.5 && state.RunMode == ERunMode.Auto, "Ранняя пауза");
            turns.Tick(0.5);
            Check(state.AtBoundary && calculation._completed == 2 && state.CurrentTurnNumber == 1, "Пауза без готового хода");
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(0);
            turns.Tick(1);
            Check(state.AtBoundary && state.CurrentTurnNumber == 2 && calculation._completed == 3 &&
                state.RunMode == ERunMode.Paused, "Одиночный шаг");
        }

        // Держим расчёт незавершённым независимо от скорости фонового потока.
        private static void VerifyPausedCalculation()
        {
            var state = new GameStateService();
            var world = ThinkerVerification.World();
            var ship = world.Systems[0].State.Ships[0];
            var calculation = new TurnControllerVerification { _ready = true };
            var turns = new TurnController(state, calculation, initial: world);
            turns.Tick(0);
            Check(turns.CanSave && !state.TryOrder(ship.Uid.Id, default) &&
                !state.TryOrder(ship.Uid.Id, new ShipOrder { Type = EOrderType.Attack, TargetId = ship.Uid.Id + 1 }),
                "Ошибка приказа изменила доступность границы или пропущена проверка оружия");
            turns.Tick(0);
            Check(calculation._started == 1 && turns.CanSave, "Пересчёт без принятой правки");
            var hold = new ShipOrder { Type = EOrderType.Hold };
            Check(state.TryAddOrder(ship.Uid.Id, hold) && !turns.CanSave, "Остался доступен прежний результат");
            calculation._ready = false;
            turns.Tick(0);
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(1);
            Check(calculation._started == 2 && calculation._target == world.Turn + 1 &&
                state.Current == world && !state.AtBoundary && state.RunMode == ERunMode.Paused &&
                !state.TryRemoveLastOrder(ship.Uid.Id) && ship.Work.Mission.Order.Type == EOrderType.Hold,
                "Запрос шага опубликовал устаревший результат или изменил N во время чтения");
            state.SetRequestedRunMode(ERunMode.Paused);
            calculation._ready = true;
            turns.Tick(0);
            Check(state.TryRemoveLastOrder(ship.Uid.Id) && ship.Work.Mission.Order.Type == EOrderType.Deliver,
                "После пересчёта не открылся ввод");
            turns.Tick(0);
            turns.Tick(0);
            Check(calculation._started == 3 && calculation._completed == 3 && calculation._target == world.Turn + 1 &&
                state.CurrentTurnNumber == world.Turn, "Пересчёт продвинул время или повторился без правок");
        }
        // Завершение, отказ или снятие верхнего поручения не должны снять и следующее.
        private static void VerifyFinishedTask()
        {
            foreach (bool failed in new[] { false, true })
            {
                var world = ThinkerVerification.World(failed ? 0 : VerificationConsts.DeliveryQuantity);
                var ship = world.Systems[0].State.Ships[0];
                var delivery = ship.Work.Mission.Order;
                ship.Work.Mission.Order = new ShipOrder { Type = EOrderType.Hold };
                ShipDecisions.TryEdit(ship, world.Turn, EOrderEdit.Add, delivery);
                do world = ThinkerVerification.Step(world, -1);
                while (!failed && world.Turn < VerificationConsts.DeliveryTurn);
                int dock = failed ? 0 : 1;
                ship = world.Systems[0].Stations[dock].Module<DockModuleState>().DockedShips[0];
                var next = ThinkerVerification.Step(world, -1);
                var resumed = next.Systems[0].Stations[dock].Module<DockModuleState>().DockedShips[0];
                Check(resumed.Work.Mission.Command.Type == ECommandType.Hold && resumed.Work.Suspended == null &&
                    ship.Work.Mission.Order.Type == EOrderType.Deliver, "Не возобновлена нижняя задача или изменён исходный стек");
                Check(ShipDecisions.TryEdit(ship, world.Turn, EOrderEdit.Remove, default) &&
                    ship.Work.Mission.Order.Type == EOrderType.Hold && ship.Work.Suspended == null &&
                    ship.Work.CompletedOn == resumed.Work.CompletedOn && ship.Work.Failure == resumed.Work.Failure,
                    "Результат завершённой задачи при снятии отличается от обычного хода");
            }
        }


        // Карта и система игрока остаются в A. Пересчитываем отправление из B, затем отменяем его на той же паузе.
        private static void VerifyRemoteJump()
        {
            foreach (bool cancel in new[] { false, true })
            {
                var world = ThinkerVerification.World();
                world.SeatPlayer(new UID(EEntityType.Individ, VerificationConsts.PilotId), 0, VerificationConsts.PlayerShipId);
                var remote = ThinkerVerification.Transport(VerificationConsts.PlayerShipId + 1, world.Systems[0].OwnerFrac);
                Check(JumpPoint.TryCreate(world.Systems, 1, 0, out var gate), "Нет ворот B → A");
                remote.Position = gate.Center;
                world.Systems[1].State.Ships.Add(remote);
                var state = new GameStateService();
                using var calc = new TurnCalculation();
                var turns = new TurnController(state, calc, initial: world);
                state.SelectSystemByIndex(0);
                Wait(turns, () => turns.CanSave);
                int id = remote.Uid.Id;
                Check(state.TryOrder(id, new ShipOrder { Type = EOrderType.Jump, TargetSystem = 0 }) &&
                    !state.TryOrder(id, ShipOrder.Move(UnityEngine.Vector3.up)) &&
                    remote.Work.Mission.Order.Type == EOrderType.Jump, "Удалённый приказ или отказ изменил цель");
                Wait(turns, () => turns.CanSave);
                var hold = new ShipOrder { Type = EOrderType.Hold };
                if (cancel) Check(state.TryOrder(id, hold), "Не отменено подготовленное отправление");
                state.SetRequestedRunMode(ERunMode.Step);
                Wait(turns, () => state.CurrentTurnNumber == world.Turn + 1);
                turns.Tick(SimulationConsts.DefaultPlaybackSeconds);
                Wait(turns, () => turns.CanSave);
                Check(state.Current.Transit.Count == (cancel ? 0 : 1) &&
                    state.Current.Systems[1].State.Ships.Count == (cancel ? 1 : 0) &&
                    state.TryAddOrder(id, hold) == cancel, "Потерян удалённый приказ или доступен корабль в переходе");
            }
        }

        // Покупка уже состоялась. Поверх обратного пути добавляем и снимаем несколько задач.
        private static void VerifyStack()
        {
            var paid = ThinkerVerification.Step(ThinkerVerification.World(), -1);
            var ship = paid.Systems[0].Stations[0].Module<DockModuleState>().DockedShips[0];
            int id = ship.Uid.Id;
            long money = ship.Owner.Money;
            var hold = new ShipOrder { Type = EOrderType.Hold };
            var state = new GameStateService();
            using var calc = new TurnCalculation();
            var turns = new TurnController(state, calc, initial: paid);
            Wait(turns, () => turns.CanSave);
            Check(ship.Work.Mission.Command.Type == ECommandType.Buy && ship.Work.Mission.Command.Status == ECommandStatus.Success,
                $"Исходная покупка не прошла. {ship.Work.Mission.Command.Reason}");
            Check(state.TryAddOrder(id, hold) && state.TryAddOrder(id, hold) && state.TryOrder(id, hold), "Правка задач в доке");
            Check(ship.Work.Suspended?.Next?.Frame.Order.Type == EOrderType.Deliver, "Потеря рейса до пересчёта");
            Wait(turns, () => turns.CanSave);
            using var buffer = new MemoryStream();
            turns.Save(buffer);
            buffer.Position = 0;
            turns.Load(buffer);
            ship = state.Current.Systems[0].Stations[0].Module<DockModuleState>().DockedShips[0];
            Check(state.TryRemoveLastOrder(id) && ship.Work.Mission.Order.Type == EOrderType.Hold, "Снята лишняя задача");
            Check(state.TryRemoveLastOrder(id) && ship.Work.Mission.Order.Type == EOrderType.Deliver &&
                RouteProgram.Returning(ship.Work.Mission.Step) && ship.Work.Suspended == null,
                $"После снятия задач не восстановился обратный путь. {ship.Work.Mission.Order.Type} {ship.Work.Mission.Step}");
            state.SetRequestedRunMode(ERunMode.Step);
            Wait(turns, () => state.CurrentTurnNumber == paid.Turn + 1);
            var flight = state.Current;
            Check(flight.Systems[0].State.Ships[0].Work.Mission.Command.Type == ECommandType.Undock &&
                ship.Cargo.Used == VerificationConsts.DeliveryQuantity, "После снятия приказа повторена покупка");
            while (flight.Turn < VerificationConsts.DeliveryTurn) flight = ThinkerVerification.Step(flight, -1);
            Check(flight.Systems[0].Stations[1].Cargo.Used == VerificationConsts.DeliveryQuantity &&
                flight.Systems[0].OwnerFrac.Money == money, "После прерывания потерян груз или повторно списаны деньги");
        }

        private static void VerifyFile()
        {
            string path = System.IO.Path.Combine(UnityEngine.Application.dataPath, "..", "Temp", $"turn-{Guid.NewGuid():N}.u01");
            try
            {
                var state = new GameStateService();
                using var calc = new TurnCalculation();
                var initial = ThinkerVerification.World();
                int firstTurn = initial.Turn + 1;
                var controller = new TurnController(state, calc, 1, initial);
                state.SetRequestedRunMode(ERunMode.Step);
                Wait(controller, () => state.CurrentTurnNumber == firstTurn);
                controller.RequestSave(path);
                controller.Tick(0.5);
                Check(!System.IO.File.Exists(path), "Файл записан до границы хода");
                controller.Tick(0.5);
                Wait(controller, () => controller.CanSave);
                Check(System.IO.File.Exists(path), "Пропущена запись на границе");
                state.SetRequestedRunMode(ERunMode.Step);
                controller.Tick(0);
                controller.RequestSave(path);
                controller.Tick(1);
                Wait(controller, () => controller.CanSave);
                using (var stream = System.IO.File.OpenRead(path)) controller.Load(stream);
                Check(state.CurrentTurnNumber == firstTurn + 1 && state.SelectedSystemIndex < 0 && state.AtBoundary,
                    "Повторная запись или восстановление карты");
            }
            finally
            {
                System.IO.File.Delete(path);
                System.IO.File.Delete(path + ".tmp");
            }
        }

        // Версии 1 и 2 хранят груз в модуле. Версии 3 и 4 используют общий склад без настройки целевого запаса.
        private static void VerifyLegacySave(string fixture, bool playerStation = false, bool docked = false)
        {
            var state = new GameStateService();
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc);
            using var file = File.OpenRead(Path.Combine(Application.dataPath, VerificationConsts.SaveFixtures, fixture));
            controller.Load(file);
            Check(file.Position == file.Length && state.Current.Player == null &&
                state.CurrentTurnNumber == VerificationConsts.LegacyTurn, $"Неверная граница ходов в {fixture}");
            var station = state.Current.Systems[0].Stations[0];
            Check(station.Cargo.Used == VerificationConsts.LegacyStationStock, $"Потерян груз станции из {fixture}");
            if (docked)
            {
                var market = (TradeModuleState)Array.Find(station.Modules, m => m.Type == EStationModuleType.Trade).State;
                var settings = ((TradeModuleData)Array.Find(station.Modules, m => m.Type == EStationModuleType.Trade).Data).Settings;
                Check(settings.AllowExternalTrade && settings.Resale.Count == 0, $"Неверные настройки старого рынка из {fixture}");
                Check(market.OrdersSell.Count == 0, "При загрузке старого рынка вернулась пустая заявка");
                var dock = (DockModuleState)Array.Find(station.Modules, m => m.Type == EStationModuleType.Dock).State;
                Check(dock.DockedShips.Count == 1 && dock.DockedShips[0].Uid.Id == VerificationConsts.PlayerShipId &&
                    dock.DockedShips[0].Cargo.Used == VerificationConsts.LegacyDockedStock, "Потерян транспорт из старого дока");
            }
            if (playerStation)
                Check(station.Owner?.FractionType == EFractionTypes.Player,
                    $"Не восстановлен владелец станции игрока из {fixture}");
        }

        // Снимок версии 13 сделан сразу после покупки, до обработки успеха на следующем ходу.
        private static void VerifyLegacyPurchase()
        {
            var state = new GameStateService();
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc);
            using var file = File.OpenRead(Path.Combine(Application.dataPath, VerificationConsts.SaveFixtures, "TradeV13.bytes"));
            controller.Load(file);
            var port = state.Current.Systems[0].Stations[0];
            var dock = (DockModuleState)Array.Find(port.Modules, m => m.Type == EStationModuleType.Dock).State;
            var ship = dock.DockedShips[0];
            var purchase = ship.Work.Mission.Command;
            Check(file.Position == file.Length && purchase.Type == ECommandType.Buy && purchase.Status == ECommandStatus.Success &&
                purchase.Available == VerificationConsts.DeliveryQuantity && purchase.TradeAmount == 0 && purchase.TradeTotalCents == 0,
                "Неверное восстановление покупки из версии 13");
            var next = ThinkerVerification.Step(state.Current, 0);
            Check(next.Events.TrueForAll(e => e.Command != ECommandType.Buy) && next.Systems[0].OwnerFrac.Money == ship.Owner.Money &&
                next.Systems[0].State.Ships[0].Cargo.Used == VerificationConsts.DeliveryQuantity,
                "После загрузки версии 13 повторена покупка или потерян груз");
        }

        // Выбор системы, присутствие пилота и запись следующего хода могут различаться.
        private static void VerifyPlayerTransit()
        {
            var state = new GameStateService();
            var start = ThinkerVerification.World();
            start.Turn = 20;
            var hold = new ShipOrder { Type = EOrderType.Hold };
            var remote = ThinkerVerification.Transport(43, start.Systems[0].OwnerFrac);
            remote.PilotUid = default; // В удалённой системе работает автопилот.
            remote.Work.Mission.Order = hold;
            start.Systems[1].State.Ships.Add(remote);
            var ship = start.Systems[0].State.Ships[0];
            Check(JumpPoint.TryCreate(start.Systems, 0, 1, out var from), "Нет входа");
            ship.Position = from.Center;
            ship.Work.Mission.Order = new ShipOrder { Type = EOrderType.Jump, TargetSystem = 1 };
            start.SeatPlayer(new UID(EEntityType.Individ, VerificationConsts.PilotId), 0, VerificationConsts.PlayerShipId);
            using var calc = new TurnCalculation();
            var turns = new TurnController(state, calc, 1, start);
            var card = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(StationVerificationConsts.StationCard).CloneTree();
            var controls = new StationTradeControls(card.Q("StationTrade"), state);
            int stationId = start.Systems[0].Stations[1].Uid.Id;

            void CheckTradeBlocked()
            {
                var station = state.Current.Systems[0].Stations[1];
                controls.Show(0, station);
                Check(state.Current.Player.InTransit && state.AtBoundary && state.RunMode == ERunMode.Paused &&
                    turns.CanSave, "Проверка связи должна проходить на паузе в переходе");
                Check(!state.TrySetStationTrade(0, stationId, true) && turns.CanSave && state.AtBoundary,
                    "Попытка смены настроек в переходе нарушила границу хода");
                Check(controls.Panel.style.display.value == DisplayStyle.None && state.StationMarket(station) == null &&
                    StationTradePlanner.MarketFor(station) == null, "В переходе открылись настройки или отменилось закрытие рынка");
            }

            void Restore()
            {
                Wait(turns, () => turns.CanSave);
                using var buffer = new System.IO.MemoryStream();
                turns.Save(buffer);
                buffer.Position = 0;
                turns.Load(buffer);
            }

            void Advance()
            {
                int next = state.CurrentTurnNumber + 1;
                state.SetRequestedRunMode(ERunMode.Step);
                Wait(turns, () => state.CurrentTurnNumber == next);
                turns.Tick(1);
                Wait(turns, () => turns.CanSave);
            }

            state.SelectSystemByIndex(1);
            Check(!state.ActivateLocalFromSelectedSystem() && !state.TryOrder(43, ShipOrder.Move(Vector3.up)) &&
                state.TryAddOrder(43, hold), "Права на удалённый приказ или указание точки");
            Wait(turns, () => turns.CanSave);
            controls.Show(0, state.Current.Systems[0].Stations[1]);
            Check(controls.Panel.style.display.value == DisplayStyle.Flex && state.TrySetStationTrade(0, stationId, false),
                "Рассчитанный вылет преждевременно отключил связь со станцией");
            Restore();
            Check(state.SelectedSystemIndex == 1 && state.PlayerSystemIndex == 0 &&
                state.TryRemoveLastOrder(43), "После загрузки недоступен удалённый корабль");
            Advance();
            Check(state.ActiveLocalSystemIndex == 0 && state.Current.Player.InTransit &&
                !state.TryOrder(VerificationConsts.PlayerShipId, hold), "Отправление из A");
            CheckTradeBlocked();
            state.ClearSelectedSystem();
            Restore();
            Check(state.ActiveLocalSystemIndex == 0 && state.PlayerSystemIndex < 0, "Потерян ход отправления");
            CheckTradeBlocked();
            Advance();
            Advance();
            Restore(); // Граница 23/24. В B уже подготовлена запись с прибытием.
            Check(state.CurrentTurnNumber == 23 && state.ActiveLocalSystemIndex < 0 &&
                state.SelectedSystemIndex < 0 && state.Current.Player.InTransit &&
                !state.TryOrder(43, hold), "Досрочное управление в B после загрузки");
            CheckTradeBlocked();
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(0);
            Check(state.CurrentTurnNumber == 24 && state.ActiveLocalSystemIndex == 1 &&
                state.PlayerSystemIndex == 1 && state.Current.Player.ShipId == VerificationConsts.PlayerShipId &&
                state.SelectedSystemIndex < 0, "Запись прибытия не открылась независимо от карты");
            var visible = state.Galaxy[1].State.CurrShipSnapshots;
            Check(visible.Count == 1 && visible[0].Uid.Id == 43, "Корабль появился в начале хода");
            turns.Tick(0.999);
            Check(visible.Count == 1, "Корабль появился до границы");
            turns.Tick(0.01);
            Wait(turns, () => turns.CanSave);
            Check(visible.Count == 2 && state.TryOrder(43, hold), "Нет прибытия или приказа в B");
            Wait(turns, () => turns.CanSave);
            controls.Show(0, state.Current.Systems[0].Stations[1]);
            Check(controls.Panel.style.display.value == DisplayStyle.Flex && !card.Q<Toggle>("ExternalTrade").value &&
                state.TrySetStationTrade(0, stationId, true), "После выхода в B не восстановилась связь со станцией в A");
            Advance();
            Check(StationTradePlanner.MarketFor(state.Current.Systems[0].Stations[1]) != null,
                "После восстановления связи рынок не открылся");
            Debug.Log("STATION_TRADE_TRANSIT_PASS");
        }

        private static void VerifyOrders(double seconds)
        {
            var state = new GameStateService();
            var world = ThinkerVerification.World();
            world.Turn = 0;
            world.SeatPlayer(new UID(EEntityType.Individ, VerificationConsts.PilotId), 0, VerificationConsts.PlayerShipId);
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc, seconds, world);
            state.SelectSystemByIndex(0);
            Check(state.TryOrder(VerificationConsts.PlayerShipId, new ShipOrder { Type = EOrderType.Hold }), "Первый приказ");
            state.SetRequestedRunMode(ERunMode.Auto);
            Wait(controller, () => state.CurrentTurnNumber == 1);
            controller.Tick(seconds / 2);
            Check(!state.TryOrder(VerificationConsts.PlayerShipId, ShipOrder.Move(Vector3.up)), "Показ изменил задачу в N");
            state.SetRequestedRunMode(ERunMode.Paused);
            controller.Tick(seconds / 2);
            Wait(controller, () => state.AtBoundary);
            Check(state.Galaxy[0].State.Ships[0].Position == Vector3.zero, "Изменено положение в N");
            for (int i = 1; i <= 5; i++)
                Check(state.TryOrder(VerificationConsts.PlayerShipId, ShipOrder.Move(Vector3.up * i)), "Правка на паузе отклонена");
            Check(state.Current.Systems[0].State.Ships[0].Work.Mission.Order.Point.y == 5 && !controller.CanSave,
                "Последний приказ не заменил вершину или доступен устаревший результат");
            Wait(controller, () => controller.CanSave);
            // Разрешено исправить приказ и после восстановления уже подготовленного хода.
            using (var buffer = new System.IO.MemoryStream())
            {
                controller.Save(buffer);
                buffer.Position = 0;
                controller.Load(buffer);
                Check(state.AtBoundary && state.Current.Systems[0].State.Ships[0].Work.Mission.Order.Point.y == 5,
                    "После восстановления потерян приказ из снимка");
            }
            state.TryOrder(VerificationConsts.PlayerShipId, ShipOrder.Move(Vector3.up));
            Check(!state.AtBoundary, "Старый снимок доступен после правки");
            Wait(controller, () => state.AtBoundary);
            bool seen = false;
            state.StateChanged += () =>
            {
                if (state.CurrentTurnNumber != 2 || seen) return;
                seen = true;
                Check(state.Previous.Turn == 1 && state.Current.Turn == 2 && state.TurnProgress == 0 &&
                    state.Previous.Systems[0].State.Ships[0].Work.Mission.Order.Point == Vector3.up &&
                    state.Galaxy[0].State.CurrShipSnapshots.Count == 1, "Публикация частями");
            };
            state.SetRequestedRunMode(ERunMode.Step);
            controller.Tick(0);
            Check(seen && state.Galaxy[0].State.Ships[0].Position == Vector3.up, "Приказ на паузе не применён");
        }

        private static void Wait(TurnController controller, Func<bool> ready)
        {
            Check(SpinWait.SpinUntil(() => { controller.Tick(0); return ready(); }, TimeSpan.FromSeconds(VerificationConsts.TimeoutSeconds)),
                "Превышено время ожидания хода");
        }

        private static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException(reason);
        }
    }
}
