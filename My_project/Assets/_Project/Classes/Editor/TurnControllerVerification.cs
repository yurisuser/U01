using System;
using System.Collections.Generic;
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
        private int _closed;
        private int _target;

        public int PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local, ShipTurnPlayback playback,
            IReadOnlyDictionary<int, ShipOrder> manual)
        {
            target.Turn = source.Turn + 1;
            target.Systems = Array.Empty<StarSys>();
            Check(target.Turn == ++_target, "Повтор или пропуск подготовки");
            return local;
        }

        public void CloseInput(IReadOnlyDictionary<int, StationTradeSettings> trade = null) => _closed++;
        public bool TryCompleteTurn() => _ready;
        public void Revise(IReadOnlyDictionary<int, ShipOrder> orders) => throw new InvalidOperationException();

        [MenuItem("Tools/Tests/Verify Turn Controller")]
        public static void Run()
        {
            VerifyBoundary();
            VerifyFile();
            VerifyLegacySave("StationV1.bytes");
            VerifyLegacySave("StationV2.bytes");
            VerifyLegacySave("StationV3.bytes", playerStation: true);
            VerifyLegacySave("StationV4.bytes", playerStation: true);
            VerifyLegacySave("StationV5.bytes", playerStation: true, docked: true);
            VerifyLegacySave("StationV6.bytes", playerStation: true, docked: true);
            VerifyLegacyPurchase();
            VerifyPlayerTransit();
            VerifyOrders(1);
            VerifyOrders(2);
            ThinkerVerification.Run();
            Debug.Log("TURN_VERIFICATION_PASS");
        }

        private static void VerifyBoundary()
        {
            var state = new GameStateService();
            var calculation = new TurnControllerVerification();
            bool mapReady = false;
            var turns = new TurnController(state, calculation, 1, viewReady: _ => mapReady);
            state.SetRequestedRunMode(ERunMode.Auto);
            turns.Tick(5);
            Check(state.TurnProgress == 1 && calculation._closed == 1 && !state.AtBoundary, "Ожидание");
            calculation._ready = true;
            // Имитируем задержку загрузки карты.
            turns.Tick(5);
            turns.Tick(5);
            Check(state.AtBoundary && state.CurrentTurnNumber == 0 && calculation._closed == 1 &&
                calculation._target == 1 && state.RequestedRunMode == ERunMode.Auto, "Ход ушёл вперёд при загрузке");
            mapReady = true;
            turns.Tick(5);
            Check(state.TurnProgress == 0 && state.CurrentTurnNumber == 1 && calculation._target == 2, "Публикация");
            state.SetRequestedRunMode(ERunMode.Paused);
            turns.Tick(0.5);
            Check(state.TurnProgress == 0.5 && state.RunMode == ERunMode.Auto, "Ранняя пауза");
            turns.Tick(0.5);
            Check(state.AtBoundary && calculation._closed == 2 && state.CurrentTurnNumber == 1, "Пауза без готового хода");
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(0);
            turns.Tick(1);
            Check(state.AtBoundary && state.CurrentTurnNumber == 2 && calculation._closed == 3 &&
                state.RunMode == ERunMode.Paused, "Одиночный шаг");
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
            remote.PilotUid = default; // Автопилот не даёт права управлять кораблём из другой системы.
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
                Check(!state.TrySetStationTrade(0, stationId, true) && !state.Orders.TryGetTrade(stationId, out _) &&
                    turns.CanSave && state.AtBoundary, "Настройки в переходе изменили буфер или сорвали сохранение");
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
            Check(!state.ActivateLocalFromSelectedSystem() && !state.TryOrder(43, hold), "Управление через обзор B");
            Wait(turns, () => turns.CanSave);
            controls.Show(0, state.Current.Systems[0].Stations[1]);
            Check(controls.Panel.style.display.value == DisplayStyle.Flex && state.TrySetStationTrade(0, stationId, false),
                "Рассчитанный вылет преждевременно отключил связь со станцией");
            Restore();
            Check(state.SelectedSystemIndex == 1 && state.PlayerSystemIndex == 0 &&
                !state.TryOrder(43, hold), "Сохранение подменило присутствие выбором карты");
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
            state.TryOrder(VerificationConsts.PlayerShipId, new ShipOrder { Type = EOrderType.Hold });
            state.SetRequestedRunMode(ERunMode.Auto);
            Wait(controller, () => state.CurrentTurnNumber == 1);
            controller.Tick(seconds / 2);
            for (int i = 1; i <= 5; i++)
                Check(state.TryOrder(VerificationConsts.PlayerShipId, ShipOrder.Move(Vector3.up * i)), "Приказ игрока отклонён");
            state.SetRequestedRunMode(ERunMode.Paused);
            controller.Tick(seconds / 2);
            Wait(controller, () => state.AtBoundary);
            Check(state.Galaxy[0].State.Ships[0].Position == Vector3.zero, "Изменено положение в N");
            Check(state.Orders.TryGet(VerificationConsts.PlayerShipId, out var order) && order.Point.y == 5, "Потерян последний клик");
            // Разрешено исправить приказ и после восстановления уже подготовленного хода.
            using (var buffer = new System.IO.MemoryStream())
            {
                controller.Save(buffer);
                buffer.Position = 0;
                controller.Load(buffer);
                Check(state.AtBoundary && state.Orders.TryGet(VerificationConsts.PlayerShipId, out var saved) && saved.Point.y == 5,
                    "После восстановления потерян отложенный приказ");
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
                    !state.Orders.TryGet(VerificationConsts.PlayerShipId, out _) && state.Galaxy[0].State.CurrShipSnapshots.Count == 1, "Публикация частями");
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
