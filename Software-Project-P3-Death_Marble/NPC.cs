using System;
using System.Collections.Generic;
using System.Linq;

namespace Software_Project_P3_Death_Marble
{
    internal sealed class NPC
    {
        private readonly Random random = new();

        // 선호 주사위 숫자 선택
        public int SelectPreferredNumber()
        {
            return random.Next(1, 7);
        }

        // 갈림길 자동 선택
        public int SelectPath(
            IReadOnlyList<PathChoiceOption> options)
        {
            return options
                .Where(option => option.IsSelectable)
                .OrderByDescending(option => option.Weight)
                .ThenBy(option => random.Next())
                .Select(option => option.PathIndex)
                .DefaultIfEmpty(-1)
                .First();
        }

        // 사용할 카드 선택
        public int SelectCard(
            Player self,
            IReadOnlyList<Player> players)
        {
            int bestIndex = -1;
            double bestScore = 0;

            for (int i = 0; i < self.Cards.Count; i++)
            {
                CardData card = self.Cards[i];

                if (!card.Usable)
                    continue;

                double score = EvaluateCard(
                    card, self, players);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        // 카드 효과 평가
        private double EvaluateCard(
            CardData card,
            Player self,
            IReadOnlyList<Player> players)
        {
            double score = 0;

            var enemies = players
                .Where(p => p.Id != self.Id &&
                            !p.IsEliminated)
                .ToList();

            foreach (EffectData effect in card.Effects)
            {
                switch (effect.Type)
                {
                    case EffectType.Heal:

                        if (effect.Target == TargetType.Self)
                        {
                            int recovery = Math.Min(
                                effect.Amount,
                                Math.Max(0, self.MaxHP - self.HP));

                            score += self.HP <= 30
                                ? recovery * 2.0
                                : recovery * 0.8;
                        }
                        break;

                    case EffectType.Damage:

                        if (effect.Target == TargetType.Self)
                        {
                            score -= effect.Amount * 2.0;
                        }
                        else if (
                            effect.Target == TargetType.Other &&
                            enemies.Count > 0)
                        {
                            Player target = enemies
                                .OrderBy(p => p.HP)
                                .First();

                            score += effect.Amount;

                            if (target.HP <= effect.Amount)
                                score += 100;
                        }
                        else if (
                            effect.Target == TargetType.All)
                        {
                            score += enemies.Count *
                                     effect.Amount;

                            score -= effect.Amount * 2.0;
                        }
                        break;
                }
            }

            return score;
        }

        // 카드 사용 대상 선택
        public int SelectTarget(
            Player self,
            IReadOnlyList<Player> players,
            IReadOnlyList<int> allowedTargets)
        {
            return players
                .Where(p => p.Id != self.Id &&
                            !p.IsEliminated &&
                            allowedTargets.Contains(p.Id))
                .OrderBy(p => p.HP)
                .Select(p => p.Id)
                .DefaultIfEmpty(-1)
                .First();
        }

        // 순간이동 목적지 선택
        public int SelectTeleportDestination(
            Player self,
            StageData stage,
            IReadOnlyList<int> allowedTiles)
        {
            return allowedTiles
                .Where(index =>
                    index >= 0 &&
                    index < stage.Map.Tiles.Count)
                .OrderByDescending(index =>
                    EvaluateTile(
                        stage.Map.Tiles[index], self))
                .Select(index => index)
                .DefaultIfEmpty(-1)
                .First();
        }

        // 타일 평가 함수
        public double EvaluateTile(
            TileData tile,
            Player self)
        {
            return tile.Type switch
            {
                TileType.Heal =>
                    Math.Min(
                        tile.Amount,
                        Math.Max(0, self.MaxHP - self.HP))
                    * (self.HP <= 30 ? 2.0 : 1.0),

                TileType.Card =>
                    self.Cards.Count < 3 ? 20 : 0,

                TileType.Damage =>
                    self.HP <= tile.Amount
                        ? -1000
                        : -tile.Amount,

                TileType.Prison => -30,

                TileType.Hole => -25,

                TileType.Teleport => 10,

                _ => 0
            };
        }
    }
}