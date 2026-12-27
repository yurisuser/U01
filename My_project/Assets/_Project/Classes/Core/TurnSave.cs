using System;
using System.Collections.Generic;
using System.IO;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Core
{
    // Файл содержит ровно два хода. Ссылки на общий счёт восстанавливаются внутри каждого снимка.
    internal sealed class TurnSave
    {
        public WorldSnapshot Current;
        public WorldSnapshot Next;
        public ShipTurnPlayback Playback;
        public Dictionary<int, ShipOrder> Orders;
        public Dictionary<int, StationTradeSettings> Trade;
        public int[][] Constellations;
        public int Selected;
        public int ActiveLocal; // Запись уже показанного N.
        public int Local;       // Готовая запись N+1.
        public bool Paused;

        public void Write(Stream stream)
        {
            using var archive = new TurnArchive(stream, false);
            archive.Transfer(this);
        }

        public static TurnSave Read(Stream stream)
        {
            using var archive = new TurnArchive(stream, true);
            var result = new TurnSave();
            archive.Transfer(result);
            return result;
        }
    }
}
