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

        private static readonly Node[] Delivery = CompileDelivery();
        private static readonly int ReturnStart = Array.FindIndex(Delivery, step => step.Operation == ECommandType.Buy) + 1;

        // Имя этапа в сохранении не зависит от индекса развёрнутой инструкции.
        internal static string Name(int step)
        {
            var operation = At(step);
            return (Returning(step) ? "receiver." : "seller.") + operation;
        }

        internal static int Resolve(string name)
        {
            for (int step = 0; step < Delivery.Length; step++)
                if (Name(step) == name) return step;
            throw new System.IO.InvalidDataException($"Неизвестный шаг рейса {name}");
        }

        private static Node[] CompileDelivery()
        {
            var visit = new Node(new Node(ECommandType.Move), new Node(ECommandType.Dock));
            var root = new Node(visit, new Node(ECommandType.Buy, immediate: true), visit, new Node(ECommandType.Unload));
            var code = new List<Node>();
            Emit(root, code);
            return code.ToArray();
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

        internal static ECommandType At(int step) => step == Delivery.Length ? ECommandType.None : Delivery[step].Operation;
        internal static bool Returning(int step) => step >= ReturnStart;

        // Успех стыковки открывает только предусмотренное схемой действие в том же доке и ходу.
        internal static void ContinueAfterDock(ref TaskFrame task)
        {
            if (task.Order.Type != EOrderType.Deliver || task.Command.Status != ECommandStatus.Success ||
                At(task.Step) != ECommandType.Dock) return;
            int next = task.Step + 1;
            if (next >= Delivery.Length || !Delivery[next].Immediate) return;
            task.Step = next;
            task.Command = new ShipCommand
            {
                Type = At(next), Target = task.Command.Target, Status = ECommandStatus.Running
            };
        }
    }
}
