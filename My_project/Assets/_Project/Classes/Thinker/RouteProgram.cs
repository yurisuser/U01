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
            public readonly CommandType Operation;
            public readonly Node[] Children;
            public Node(CommandType operation) => Operation = operation;
            public Node(params Node[] children) => Children = children;
        }

        private static readonly CommandType[] Delivery = CompileDelivery();

        private static CommandType[] CompileDelivery()
        {
            var visit = new Node(new Node(CommandType.Move), new Node(CommandType.Dock));
            var root = new Node(visit, new Node(CommandType.Buy), visit, new Node(CommandType.Unload));
            var code = new List<CommandType>();
            Emit(root, code);
            return code.ToArray();
        }

        private static void Emit(Node node, List<CommandType> code)
        {
            if (node.Children == null) code.Add(node.Operation);
            else foreach (var child in node.Children) Emit(child, code);
        }

        public static void Enter(ref int count, int shipId, int turn)
        {
            if (++count > ThinkerConsts.BlockLimit)
                throw new InvalidOperationException($"Ход {turn}, корабль {shipId}, превышен лимит блоков {ThinkerConsts.BlockLimit}");
        }

        internal static CommandType At(int step) => step == Delivery.Length ? CommandType.None : Delivery[step];
        internal static bool Returning(int step) => step > Array.IndexOf(Delivery, CommandType.Buy);
    }
}
