using System;
using System.Collections.Generic;
using _Project.Scripts.Const;

namespace _Project.Scripts.Thinker
{
    // Узлы описывают встроенную схему. Компилятор разворачивает общие ветви один раз.
    public static class RouteProgram
    {
        private sealed class Node
        {
            public readonly ECommandType Operation;
            public readonly Node[] Children;
            public readonly bool Immediate;
            public Node(ECommandType operation, bool immediate = false)
            {
                Operation = operation;
                Immediate = immediate;
            }
            public Node(params Node[] children) => Children = children;
        }

        private static readonly Node[] Delivery;
        private static readonly int ReturnStart;

        // У поручения на возврат уже погруженной партии нет станции-продавца.
        internal static TaskFrame Start(ShipOrder order) => new()
        {
            Order = order, Step = order.IsRoute && order.TargetId == 0 ? ReturnStart : 0
        };

        // Имя этапа в сохранении не зависит от индекса развёрнутой инструкции.
        internal static string Name(int step, in ShipOrder order)
        {
            var operation = At(step, order);
            return (Returning(step) ? "receiver." : "seller.") + operation;
        }

        internal static int Resolve(string name, in ShipOrder order)
        {
            for (int step = 0; step < Delivery.Length; step++)
                if (Name(step, order) == name) return step;
            throw new System.IO.InvalidDataException($"Неизвестный шаг рейса {name}");
        }

        // Компилируем обе части один раз. Точка входа на обратный путь не зависит от длины закупки.
        static RouteProgram()
        {
            var visit = new Node(new Node(ECommandType.Move), new Node(ECommandType.Dock));
            var purchase = new Node(visit, new Node(ECommandType.Buy, immediate: true));
            var delivery = new Node(visit, new Node(ECommandType.Unload));
            var code = new List<Node>();
            Emit(purchase, code);
            ReturnStart = code.Count;
            Emit(delivery, code);
            Delivery = code.ToArray();
        }

        private static void Emit(Node node, List<Node> code)
        {
            if (node.Children == null) code.Add(node);
            else foreach (var child in node.Children) Emit(child, code);
        }

        public static void Enter(ref int count, int shipId, int turn)
        {
            if (++count > ThinkerConsts.BlockLimit)
                throw new InvalidOperationException($"Ход {turn}, корабль {shipId}, превышен лимит блоков {ThinkerConsts.BlockLimit}");
        }

        // Обе ветви пользуются одним маршрутом. У покупателя свободный торговец проводит сделку.
        internal static ECommandType At(int step, in ShipOrder order)
        {
            if (step == Delivery.Length) return ECommandType.None;
            var operation = Delivery[step].Operation;
            if (order.Type != EOrderType.Trade) return operation;
            if (operation == ECommandType.Buy && order.LoadFromHome) return ECommandType.Load;
            return operation == ECommandType.Unload ? ECommandType.Sell : operation;
        }
        internal static bool Returning(int step) => step >= ReturnStart;

        // Успех стыковки открывает только предусмотренное схемой действие в том же доке и ходу.
        internal static void ContinueAfterDock(ref TaskFrame task)
        {
            if (!task.Order.IsRoute || task.Command.Status != ECommandStatus.Success ||
                At(task.Step, task.Order) != ECommandType.Dock) return;
            int next = task.Step + 1;
            if (next >= Delivery.Length || !Delivery[next].Immediate) return;
            task.Step = next;
            task.Command = new ShipCommand
            {
                Type = At(next, task.Order), Target = task.Command.Target, Status = ECommandStatus.Running
            };
        }
    }
}
