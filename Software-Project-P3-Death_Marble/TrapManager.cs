using System;
using System.Collections.Generic;
using System.Linq;

namespace Software_Project_P3_Death_Marble
{
    internal sealed class TrapManager
    {
        private const int MaxDistance = 5;

        private readonly Dictionary<int, Trap> traps = new();

        public IReadOnlyDictionary<int, Trap> Traps => traps;

        // BFS를 활용한 설치 가능 타일 탐색
        public List<int> GetAvailableTiles(
            Player player,
            StageData stage,
            IReadOnlyList<Player> players)
        {
            List<int> available = new();

            if (player.CurrentTile == null)
                return available;

            Queue<(TileData Tile, int Distance)> queue = new();

            HashSet<TileData> visited = new();

            queue.Enqueue((player.CurrentTile, 0));

            visited.Add(player.CurrentTile);

            while (queue.Count > 0)
            {
                var (tile, distance) = queue.Dequeue();

                int index = stage.Map.Tiles.IndexOf(tile);

                // 설치 조건 확인
                if (distance > 0 &&
                    distance <= MaxDistance &&
                    index >= 0 &&
                    tile.Type == TileType.Zone &&
                    !ReferenceEquals(tile, stage.Map.Start) &&
                    !traps.ContainsKey(index) &&
                    !players.Any(p =>
                        !p.IsEliminated &&
                        ReferenceEquals(p.CurrentTile, tile)))
                {
                    available.Add(index);
                }

                // 5칸 이상 탐색하지 않음
                if (distance >= MaxDistance)
                    continue;

                // 연결된 다음 타일 탐색
                foreach (TileData next in tile.Next)
                {
                    if (visited.Add(next))
                    {
                        queue.Enqueue((next, distance + 1));
                    }
                }
            }

            return available;
        }

        // 함정 설치
        public bool InstallTrap(
            Player player,
            StageData stage,
            IReadOnlyList<Player> players,
            int tileIndex,
            int damage)
        {
            if (damage <= 0)
                return false;

            List<int> available = GetAvailableTiles(
                player, stage, players);

            if (!available.Contains(tileIndex))
                return false;

            return traps.TryAdd(
                tileIndex,
                new Trap(
                    player.Id,
                    tileIndex,
                    damage));
        }

        // 함정 발동 및 제거
        public Trap? ActivateTrap(
            int tileIndex,
            int playerId)
        {
            if (!traps.TryGetValue(tileIndex, out Trap? trap))
                return null;

            // 자신의 함정은 발동하지 않음
            if (trap.OwnerId == playerId)
                return null;

            traps.Remove(tileIndex);

            return trap;
        }

        // 새로운 게임 시작 시 초기화
        public void Clear()
        {
            traps.Clear();
        }
    }
}