using System;
using System.Collections.Generic;
using System.Linq;

namespace Software_Project_P3_Death_Marble
{
    internal static class NPC
    {
        // 전체 플레이어 중 마지막 botCount명에 해당하는 번호를 봇으로 판별한다.
        // 예를 들어 4명 중 봇이 1명이면 4번 플레이어가 봇이다.
        public static bool IsBotSlot(int playerId, int playerCount, int botCount)
        {
            return playerId > playerCount - botCount;
        }

        // 갈림길에서 선택 가능하고 추천 표시가 붙은 경로만 후보로 남긴다.
        public static PathChoiceOption? ChoosePath(
            IEnumerable<PathChoiceOption> options, Random random)
        {
            PathChoiceOption[] recommended = options
                .Where(option => option.IsSelectable && option.IsRecommended)
                .ToArray();

            // 후보가 없으면 null을 반환하고, 있으면 그중 하나를 무작위로 선택한다.
            return recommended.Length == 0
                ? null
                : recommended[random.Next(recommended.Length)];
        }

        // 자신과 탈락한 플레이어를 제외하고, 현재 체력이 가장 낮은 상대를 선택한다.
        public static int ChooseTarget(int ownerId, IEnumerable<Player> players)
        {
            return players
                .Where(player => player.Id != ownerId && !player.IsEliminated)
                .OrderBy(player => player.HP)
                .First().Id;
        }

        // 이동할 수 있는 타일을 걸러낸 뒤 우선순위에 따라 목적지를 선택한다.
        public static int ChooseTeleportDestination(MapData map, int sourceIndex, Random random)
        {
            return map.Tiles
                // 타일마다 맵에서의 인덱스를 함께 저장한다.
                .Select((tile, index) => (Tile: tile, Index: index))
                // 출발 타일과 순간이동 타일을 제외한다.
                // 시작 타일은 순간이동 타입이어도 후보에 포함할 수 있다.
                .Where(item => item.Index != sourceIndex &&
                    (item.Tile.Type != TileType.Teleport || ReferenceEquals(item.Tile, map.Start)))
                // 회복 타일을 가장 먼저, 피해 타일을 가장 뒤에 배치한다.
                .OrderByDescending(item => item.Tile.Type == TileType.Heal)
                .ThenBy(item => item.Tile.Type == TileType.Damage)
                // 우선순위가 같은 후보끼리는 무작위로 순서를 정한다.
                .ThenBy(_ => random.Next())
                // 정렬 결과에서 첫 번째 타일의 인덱스를 반환한다.
                .First().Index;
        }
    }
}