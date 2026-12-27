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
            public Node(ECommandType operation) => Operation = operation;
            public Node(params Node[] children) => Children = children;
        }

        private static readonly ECommandType[] Delivery = CompileDelivery();

        // Имя этапа в сохранении не зависит от индекса развёрнутой инструкции.
        internal static string Name(int step)
        {
            var operation = Delivery[step];
            return (Returning(step) ? "receiver." : "seller.") + operation;
        }

        internal static int Resolve(string name)
        {
            for (int step = 0; step < Delivery.Length; step++)
                if (Name(step) == name) return step;
            throw new System.IO.InvalidDataException($"Неизвестный шаг рейса {name}");
        }

        private static ECommandType[] CompileDelivery()
        {
            var visit = new Node(new Node(ECommandType.Move), new Node(ECommandType.Dock));
            var root = new Node(visit, new Node(ECommandType.Buy), visit, new Node(ECommandType.Unload));
            var code = new List<ECommandType>();
            Emit(root, code);
            return code.ToArray();
        }

        private static void Emit(Node node, List<ECommandType> code)
        {
            if (node.Children == null) code.Add(node.Operation);
            else foreach (var child in node.Children) Emit(child, code);
        }

        public static void Enter(ref int count, int shipId, int turn)
        {
            if (++count > ThinkerConsts.BlockLimit)
                throw new InvalidOperationException($"Ход {turn}, корабль {shipId}, превышен лимит блоков {ThinkerConsts.BlockLimit}");
        }

        internal static ECommandType At(int step) => step == Delivery.Length ? ECommandType.None : Delivery[step];
        internal static bool Returning(int step) => step > Array.IndexOf(Delivery, ECommandType.Buy);
    }
}
