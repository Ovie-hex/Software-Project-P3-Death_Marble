using System;
using System.Collections.Generic;
using System.Linq;

namespace Software_Project_P3_Death_Marble
{
    /// <summary>
    /// Owns game state and rules. MainGame communicates with this module only
    /// through the Connector game bus.
    /// </summary>
    internal sealed class Game_Manager : IDisposable
    {
        private const int MaxRound = 40;
        private const int SuddenDeathRound = 21;
        private const int TrapPlacementRange = 5;

        private sealed record SuddenDeathMilestone(
            int Round,
            int GlobalHpLoss,
            int HealReductionPercent,
            bool DoublesDamage);

        private static readonly SuddenDeathMilestone[] SuddenDeathMilestones =
        {
            new(21, 5, 10, false),
            new(25, 10, 20, false),
            new(29, 15, 40, true),
            new(33, 20, 75, true),
            new(37, 25, 100, true)
        };

        private readonly Random random = new();
        private readonly Connector.BindableEvent connector;
        private readonly Dictionary<int, int> prisonTurns = new();
        private readonly Dictionary<int, int> previousTileIndices = new();
        private readonly HashSet<int> appliedSuddenDeathMilestones = new();
        private readonly Dictionary<int, PlacedTrap> traps = new();
        private List<int> turnOrder = new();
        private PendingCardTarget? pendingCardTarget;
        private PendingTrapPlacement? pendingTrapPlacement;
        private int? pendingTeleportPlayer;
        private int pendingTeleportSourceTile = -1;
        private bool botUsedCardThisTurn;
        private bool disposed;

        private sealed record PendingCardTarget(
            int OwnerId,
            CardData Card,
            int CardIndex,
            bool IsImmediateCard,
            bool EndsTurnAfterResolution);

        private sealed record PlacedTrap(int OwnerId, int Damage);
        private sealed record PendingTrapPlacement(
            Player Owner, CardData Card, int? SelectedOther, List<int> TileIndices);

        public List<Player> Players { get; private set; } = new();
        public StageData? CurrentStage { get; private set; }
        public int CurrentPlayerIndex { get; private set; }
        public int CurrentRound { get; private set; } = 1;
        public int RemainingMoves { get; private set; }
        public bool IsGameRunning { get; private set; }
        public bool IsMoving { get; private set; }
        public bool HasRolledThisTurn { get; private set; }
        public bool IsWaitingForPath { get; private set; }
        public bool IsWaitingForTeleport => pendingTeleportPlayer.HasValue;
        public bool IsWaitingForCardTarget => pendingCardTarget != null || pendingTrapPlacement != null;
        public Player CurrentPlayer => Players.Single(player => player.Id == CurrentPlayerId);
        public int CurrentPlayerId => turnOrder.Count == 0 ? -1 : turnOrder[CurrentPlayerIndex];

        public Game_Manager()
        {
            connector = Connector.GetBindableEvent(GameConnectorNames.Bus);
            connector.Name = GameConnectorNames.GameManager;
            connector.OnInvoke = (_, payload) =>
            {
                if (payload is GameCommand command)
                    HandleCommand(command);
            };
        }

        private void HandleCommand(GameCommand command)
        {
            try
            {
                if (IsGameRunning && CurrentPlayer.IsBot &&
                    command.Type is not (GameCommandType.Initialize or
                        GameCommandType.AdvanceBotTurn or GameCommandType.AdvanceMovement))
                    return;

                switch (command.Type)
                {
                    case GameCommandType.Initialize:
                        InitializeGame(command.Stage, command.TurnOrder, command.BotCount);
                        break;
                    case GameCommandType.AdvanceBotTurn:
                        AdvanceBotTurn();
                        break;
                    case GameCommandType.RollDice:
                        RollDice(command.PreferredDiceNumber);
                        break;
                    case GameCommandType.AdvanceMovement:
                        AdvanceMovement();
                        break;
                    case GameCommandType.SelectPath:
                        SelectPath(command.Index);
                        break;
                    case GameCommandType.SelectTeleportDestination:
                        SelectTeleportDestination(command.TileIndex);
                        break;
                    case GameCommandType.UseCard:
                        UseCard(command.Index);
                        break;
                    case GameCommandType.SelectCardTarget:
                        SelectCardTarget(command.PlayerId);
                        break;
                    case GameCommandType.SelectTrapTile:
                        SelectTrapTile(command.TileIndex);
                        break;
                    case GameCommandType.CancelCardTarget:
                        CancelCardTarget();
                        break;
                }
            }
            catch (Exception exception)
            {
                Publish(GameMessageType.Error, text: exception.Message);
            }
        }

        private void InitializeGame(StageData? stage, IReadOnlyList<int> requestedOrder, int botCount)
        {
            if (stage == null)
                throw new ArgumentNullException(nameof(stage));
            if (requestedOrder == null || requestedOrder.Count is < 2 or > 4 ||
                requestedOrder.Distinct().Count() != requestedOrder.Count ||
                requestedOrder.Any(id => id < 1 || id > requestedOrder.Count))
            {
                throw new ArgumentException("플레이어 턴 순서가 올바르지 않습니다.");
            }
            if (botCount < 0 || botCount > requestedOrder.Count)
                throw new ArgumentOutOfRangeException(nameof(botCount));
            if (stage.Map.Start == null)
                throw new InvalidOperationException("스테이지에 시작 타일이 없습니다.");

            if (stage.Map.Tiles.Count == 0)
                stage.Map.Tiles.Add(stage.Map.Start);
            if (!stage.Map.Tiles.Any(tile => ReferenceEquals(tile, stage.Map.Start)))
                stage.Map.Tiles.Insert(0, stage.Map.Start);

            CurrentStage = stage;
            turnOrder = requestedOrder.ToList();
            Players = Enumerable.Range(1, turnOrder.Count)
                .Select(id =>
                {
                    bool isBot = NPC.IsBotSlot(id, turnOrder.Count, botCount);
                    return new Player(id, isBot ? $"BOT {id}" : $"PLAYER {id}", stage.Map.Start!, isBot);
                })
                .ToList();
            prisonTurns.Clear();
            previousTileIndices.Clear();
            appliedSuddenDeathMilestones.Clear();
            traps.Clear();
            foreach (int id in turnOrder)
            {
                prisonTurns[id] = 0;
                previousTileIndices[id] = -1;
            }

            CurrentPlayerIndex = 0;
            CurrentRound = 1;
            RemainingMoves = 0;
            IsGameRunning = true;
            IsMoving = false;
            HasRolledThisTurn = false;
            botUsedCardThisTurn = false;
            IsWaitingForPath = false;
            pendingTeleportPlayer = null;
            pendingTeleportSourceTile = -1;
            pendingCardTarget = null;
            pendingTrapPlacement = null;

            Log("게임이 초기화되었습니다.");
            Log("턴 순서: " + string.Join(" → ", turnOrder.Select(id => $"P{id}")));
            Log($"{CurrentPlayer.Name}의 턴입니다.");
            Publish(GameMessageType.StateChanged);
        }

        private void AdvanceBotTurn()
        {
            if (!IsGameRunning || !CurrentPlayer.IsBot)
                return;

            Player bot = CurrentPlayer;
            if (pendingTrapPlacement is { } placement)
            {
                SelectTrapTile(placement.TileIndices[random.Next(placement.TileIndices.Count)]);
            }
            else if (pendingCardTarget is { } cardTarget)
            {
                int targetId = NPC.ChooseTarget(cardTarget.OwnerId, Players);
                SelectCardTarget(targetId);
            }
            else if (IsWaitingForTeleport && CurrentStage != null)
            {
                int destination = NPC.ChooseTeleportDestination(
                    CurrentStage.Map, pendingTeleportSourceTile, random);
                SelectTeleportDestination(destination);
            }
            else if (IsWaitingForPath && bot.CurrentTile is { } tile)
            {
                PathChoiceOption? path = NPC.ChoosePath(
                    BuildPathOptions(tile, previousTileIndices[bot.Id]), random);
                if (path != null)
                    SelectPath(path.PathIndex);
                else
                {
                    IsWaitingForPath = false;
                    RemainingMoves = 0;
                    FinishMovement();
                }
            }
            else if (!IsMoving && !HasRolledThisTurn)
            {
                int cardIndex = botUsedCardThisTurn ? -1 : bot.Cards.FindIndex(card =>
                    card.Usable && (!card.HasTrapEffect || GetTrapPlacementTiles(bot).Count > 0));
                if (cardIndex >= 0)
                {
                    botUsedCardThisTurn = true;
                    UseCard(cardIndex);
                }
                else
                {
                    RollDice(preferredNumber: null);
                }
            }
        }

        private void RollDice(int? preferredNumber)
        {
            if (!IsGameRunning || IsMoving || HasRolledThisTurn ||
                IsWaitingForPath || IsWaitingForTeleport || IsWaitingForCardTarget ||
                CurrentPlayer.IsEliminated)
            {
                return;
            }

            int result = preferredNumber is int preferred
                ? DiceProbability.Roll(random, preferred, CurrentPlayer.HP, CurrentPlayer.MaxHP)
                : random.Next(1, 7);

            HasRolledThisTurn = true;
            RemainingMoves = result;
            IsMoving = true;
            Log($"{CurrentPlayer.Name} 주사위 결과: {result}");
            Publish(GameMessageType.DiceRolled, playerId: CurrentPlayer.Id, value: result);
        }

        private void AdvanceMovement()
        {
            if (!IsGameRunning || !IsMoving || IsWaitingForPath ||
                IsWaitingForTeleport || IsWaitingForCardTarget)
            {
                return;
            }

            if (RemainingMoves <= 0)
            {
                FinishMovement();
                return;
            }

            TileData? currentTile = CurrentPlayer.CurrentTile;
            if (currentTile == null)
            {
                RemainingMoves = 0;
                FinishMovement();
                return;
            }

            if (currentTile.Next.Count > 1)
            {
                IsWaitingForPath = true;
                Log("갈림길에 도착했습니다.");
                Publish(
                    GameMessageType.PathSelectionRequired,
                    playerId: CurrentPlayer.Id,
                    pathOptions: BuildPathOptions(currentTile, previousTileIndices[CurrentPlayer.Id]));
                return;
            }

            if (currentTile.Next.Count == 0)
            {
                Log("더 이상 이동할 수 없습니다.");
                RemainingMoves = 0;
                FinishMovement();
                return;
            }

            MoveToTile(CurrentPlayer, currentTile.Next[0]);
        }

        private List<PathChoiceOption> BuildPathOptions(TileData currentTile, int previousIndex)
        {
            List<PathChoiceOption> options = currentTile.Next
                .Select((tile, pathIndex) => new PathChoiceOption
                {
                    PathIndex = pathIndex,
                    TileIndex = GetTileIndex(tile),
                    Direction = GetPathDirection(currentTile, tile),
                    Weight = MeasurePathWeight(tile),
                    IsPreviousTile = GetTileIndex(tile) == previousIndex && previousIndex >= 0
                })
                .ToList();

            Dictionary<PathDirection, int> countsByDirection = options
                .Where(option => option.Direction != PathDirection.None)
                .GroupBy(option => option.Direction)
                .ToDictionary(group => group.Key, group => group.Count());

            foreach (PathChoiceOption option in options)
            {
                option.HasCardinalDirection = option.Direction != PathDirection.None;
                option.IsDirectionUnique = option.HasCardinalDirection &&
                    countsByDirection[option.Direction] == 1;
                option.IsSelectable = option.IsDirectionUnique && !option.IsPreviousTile;
            }

            int highestWeight = options
                .Where(option => option.IsSelectable)
                .Select(option => option.Weight)
                .DefaultIfEmpty(-1)
                .Max();

            foreach (PathChoiceOption option in options)
                option.IsRecommended = option.IsSelectable && option.Weight == highestWeight;

            return options;
        }

        private static PathDirection GetPathDirection(TileData source, TileData destination)
        {
            double deltaX = destination.Position.X - source.Position.X;
            double deltaY = destination.Position.Y - source.Position.Y;
            double absX = Math.Abs(deltaX);
            double absY = Math.Abs(deltaY);

            if (absX == 0 && absY == 0)
                return PathDirection.None;
            if (absX > absY)
                return deltaX < 0 ? PathDirection.Left : PathDirection.Right;
            if (absY > absX)
                return deltaY < 0 ? PathDirection.Up : PathDirection.Down;

            return PathDirection.None;
        }

        private int MeasurePathWeight(TileData firstTile)
        {
            int weight = 0;
            TileData? tile = firstTile;
            HashSet<int> visited = new();

            for (int distance = 0; distance < 6 && tile != null; distance++)
            {
                int tileIndex = GetTileIndex(tile);
                if (tileIndex < 0 || !visited.Add(tileIndex))
                    break;

                if (tile.Type is TileType.Heal or TileType.Teleport)
                    weight++;

                if (tile.Next.Count != 1)
                    break;

                tile = tile.Next[0];
            }

            return weight;
        }

        private static string GetDirectionLabel(PathDirection direction)
        {
            return direction switch
            {
                PathDirection.Up => "위쪽",
                PathDirection.Down => "아래쪽",
                PathDirection.Left => "왼쪽",
                PathDirection.Right => "오른쪽",
                _ => "알 수 없는"
            };
        }

        private void SelectPath(int pathIndex)
        {
            if (!IsGameRunning || !IsWaitingForPath || CurrentPlayer.CurrentTile is not TileData currentTile)
                return;

            List<TileData> choices = currentTile.Next;
            if (pathIndex < 0 || pathIndex >= choices.Count)
                throw new ArgumentOutOfRangeException(nameof(pathIndex));

            PathChoiceOption? selectedPath = BuildPathOptions(currentTile, previousTileIndices[CurrentPlayer.Id])
                .FirstOrDefault(option => option.PathIndex == pathIndex);
            if (selectedPath == null || !selectedPath.IsSelectable)
                return;

            IsWaitingForPath = false;
            Log($"{CurrentPlayer.Name}이(가) {GetDirectionLabel(selectedPath.Direction)} 방향을 선택했습니다.");
            MoveToTile(CurrentPlayer, choices[pathIndex]);
        }

        private void MoveToTile(Player player, TileData tile)
        {
            previousTileIndices[player.Id] = GetTileIndex(player.CurrentTile);
            player.CurrentTile = tile;
            RemainingMoves = Math.Max(0, RemainingMoves - 1);
            Publish(
                GameMessageType.PlayerMoved,
                playerId: player.Id,
                value: GetTileIndex(tile));
        }

        private void FinishMovement()
        {
            if (!IsMoving || RemainingMoves > 0)
                return;

            IsMoving = false;
            Publish(GameMessageType.MovementFinished, playerId: CurrentPlayer.Id);
            if (!IsGameRunning)
                return;

            TileData? tile = CurrentPlayer.CurrentTile;
            if (tile == null)
            {
                EndTurn();
                return;
            }

            string tileLabel = GetTileLabel(tile);
            Log(string.IsNullOrWhiteSpace(tileLabel)
                ? $"{CurrentPlayer.Name}: {GetTileIndex(tile)}번 타일 도착"
                : $"{CurrentPlayer.Name}: {tileLabel} 타일 도착");
            ResolveTileArrival(CurrentPlayer, tile);
        }

        private void ResolveTileArrival(Player player, TileData tile)
        {
            bool requiresTeleportChoice = false;

            if (!ReferenceEquals(tile, CurrentStage?.Map.Start))
            {
                switch (tile.Type)
                {
                    case TileType.Damage:
                        ChangeHP(player, -tile.Amount);
                        break;
                    case TileType.Heal:
                        ChangeHP(player, tile.Amount);
                        break;
                    case TileType.Card:
                        ReceiveCard(player);
                        break;
                    case TileType.Prison:
                        prisonTurns[player.Id] = Math.Max(prisonTurns[player.Id], 1);
                        Log($"{player.Name}이(가) 감옥에 도착해 다음 차례를 쉽니다.");
                        break;
                    case TileType.Hole:
                        MoveToRandomOtherHole(player, tile);
                        break;
                    case TileType.Teleport:
                        requiresTeleportChoice = BeginTeleportSelection(player, tile);
                        break;
                }
            }

            if (requiresTeleportChoice)
                return;

            TriggerTrap(player);
            if (CheckGameOver())
                return;
            if (IsWaitingForCardTarget)
            {
                Publish(GameMessageType.StateChanged);
                return;
            }

            EndTurn();
        }

        private void ReceiveCard(Player player)
        {
            CardData? card = DrawRandomCard();
            if (card == null)
            {
                Log("이 스테이지에는 획득할 카드가 없습니다.");
                return;
            }

            if (card.Usable)
            {
                if (!player.AddCard(card))
                    Log($"{player.Name}: 액티브 카드 보유 한도 3장 — {card.Name} 무효");
                else
                    Log($"{player.Name}: 액티브 카드 획득 — {card.Name}");
                return;
            }

            Log($"{player.Name}: 즉발 카드 발동 — {card.Name}");
            BeginOrResolveCard(player, card, -1, isImmediateCard: true, endsTurn: true);
        }

        private bool BeginTeleportSelection(Player player, TileData sourceTile)
        {
            if (CurrentStage == null || CurrentStage.Map.Tiles.Count <= 1)
            {
                Log($"{player.Name}: 이동할 다른 타일이 없습니다.");
                return false;
            }

            pendingTeleportPlayer = player.Id;
            pendingTeleportSourceTile = GetTileIndex(sourceTile);
            Log($"{player.Name}: 텔레포트 목적지를 선택하세요.");
            Publish(
                GameMessageType.TeleportSelectionRequired,
                playerId: player.Id,
                value: pendingTeleportSourceTile);
            return true;
        }

        private void SelectTeleportDestination(int destinationIndex)
        {
            if (!IsWaitingForTeleport || CurrentStage == null)
                return;
            if (destinationIndex < 0 || destinationIndex >= CurrentStage.Map.Tiles.Count ||
                destinationIndex == pendingTeleportSourceTile)
            {
                return;
            }

            Player player = Players.Single(item => item.Id == pendingTeleportPlayer);
            TileData destination = CurrentStage.Map.Tiles[destinationIndex];
            pendingTeleportPlayer = null;
            pendingTeleportSourceTile = -1;
            previousTileIndices[player.Id] = GetTileIndex(player.CurrentTile);
            player.CurrentTile = destination;
            Publish(GameMessageType.PlayerMoved, playerId: player.Id, value: destinationIndex);
            string destinationLabel = GetTileLabel(destination);
            Log(string.IsNullOrWhiteSpace(destinationLabel)
                ? $"{player.Name}: 텔레포트 — {destinationIndex}번 타일"
                : $"{player.Name}: 텔레포트 — {destinationLabel} 타일 {destinationIndex}");
            ResolveTileArrival(player, destination);
        }

        private void MoveToRandomOtherHole(Player player, TileData sourceHole)
        {
            if (CurrentStage == null)
                return;

            int sourceIndex = GetTileIndex(sourceHole);
            List<TileData> holes = CurrentStage.Map.Tiles
                .Where((tile, index) => index != sourceIndex && tile.Type == TileType.Hole)
                .ToList();
            if (holes.Count == 0)
            {
                Log($"{player.Name}: 이동할 다른 Hole 타일이 없습니다.");
                return;
            }

            TileData destination = holes[random.Next(holes.Count)];
            previousTileIndices[player.Id] = GetTileIndex(player.CurrentTile);
            player.CurrentTile = destination;
            Publish(GameMessageType.PlayerMoved, playerId: player.Id, value: GetTileIndex(destination));
            Log($"{player.Name}: 다른 Hole 타일 {GetTileIndex(destination)}로 이동했습니다.");
        }

        private void UseCard(int cardIndex)
        {
            if (!IsGameRunning || IsMoving || HasRolledThisTurn ||
                IsWaitingForPath || IsWaitingForTeleport || IsWaitingForCardTarget)
            {
                return;
            }

            if (cardIndex < 0 || cardIndex >= CurrentPlayer.Cards.Count)
                return;

            CardData card = CurrentPlayer.Cards[cardIndex];
            if (!card.Usable)
                return;

            BeginOrResolveCard(CurrentPlayer, card, cardIndex, isImmediateCard: false, endsTurn: false);
        }

        private void BeginOrResolveCard(
            Player owner,
            CardData card,
            int cardIndex,
            bool isImmediateCard,
            bool endsTurn)
        {
            if (card.HasTrapEffect && GetTrapPlacementTiles(owner).Count == 0)
            {
                Log($"{owner.Name}: 함정을 설치할 수 있는 타일이 없습니다.");
                return;
            }

            bool needsTarget = (card.Effects ?? new List<EffectData>()).Any(effect =>
                effect.Type is not (EffectType.None or EffectType.Trap) &&
                effect.Target == TargetType.Other);
            if (needsTarget)
            {
                List<int> targets = turnOrder
                    .Where(id => id != owner.Id && !Players.Single(player => player.Id == id).IsEliminated)
                    .ToList();
                if (targets.Count > 0)
                {
                    pendingCardTarget = new PendingCardTarget(
                        owner.Id,
                        card,
                        cardIndex,
                        isImmediateCard,
                        endsTurn);
                    Publish(
                        GameMessageType.CardTargetSelectionRequired,
                        text: card.Name,
                        playerId: owner.Id,
                        cardIndex: cardIndex,
                        isImmediateCard: isImmediateCard,
                        optionIndices: targets);
                    return;
                }
                Log($"{owner.Name}: 선택 가능한 대상이 없습니다.");
            }

            if (card.HasTrapEffect)
            {
                BeginTrapPlacement(owner, card, selectedOther: null);
                return;
            }

            ResolveCardEffects(owner, card, selectedOther: null);
            if (!isImmediateCard)
                owner.RemoveCard(card);
            Log($"{owner.Name}: {card.Name} 사용");
            if (CheckGameOver())
                return;
            if (!endsTurn && owner.IsEliminated)
                EndTurn();
            else
                Publish(GameMessageType.StateChanged);
        }

        private void SelectCardTarget(int targetId)
        {
            if (pendingCardTarget == null)
                return;

            PendingCardTarget pending = pendingCardTarget;
            Player? target = Players.FirstOrDefault(player => player.Id == targetId);
            if (target == null || target.IsEliminated || target.Id == pending.OwnerId)
                return;

            pendingCardTarget = null;
            Player owner = Players.Single(player => player.Id == pending.OwnerId);
            if (pending.Card.HasTrapEffect)
            {
                BeginTrapPlacement(owner, pending.Card, target.Id);
                return;
            }

            ResolveCardEffects(owner, pending.Card, target.Id);
            if (!pending.IsImmediateCard)
                owner.RemoveCard(pending.Card);
            Log($"{owner.Name}: {pending.Card.Name} 사용 · {target.Name} 선택");

            if (CheckGameOver())
                return;
            if (pending.EndsTurnAfterResolution || owner.IsEliminated)
                EndTurn();
            else
                Publish(GameMessageType.StateChanged);
        }

        private void CancelCardTarget()
        {
            if (pendingTrapPlacement == null &&
                (pendingCardTarget == null || pendingCardTarget.IsImmediateCard))
                return;

            pendingCardTarget = null;
            pendingTrapPlacement = null;
            Publish(GameMessageType.StateChanged);
        }

        private List<int> GetTrapPlacementTiles(Player owner)
        {
            List<int> candidates = new();
            int origin = GetTileIndex(owner.CurrentTile);
            if (CurrentStage == null || origin < 0)
                return candidates;

            MapData map = CurrentStage.Map;
            int startIndex = GetTileIndex(map.Start);
            HashSet<int> occupied = Players.Select(player => GetTileIndex(player.CurrentTile)).ToHashSet();
            int previousIndex = previousTileIndices[owner.Id];
            // At a fork, available exits depend on the tile we entered from.
            HashSet<(int Tile, int Previous)> visited = new() { (origin, previousIndex) };
            HashSet<int> eligible = new();
            Queue<(int Tile, int Previous, int Distance)> queue = new();
            queue.Enqueue((origin, previousIndex, 0));

            while (queue.TryDequeue(out var step))
            {
                if (step.Distance >= TrapPlacementRange)
                    continue;

                TileData tile = map.Tiles[step.Tile];
                IEnumerable<int> nextIndices = tile.Next.Count <= 1
                    ? tile.Next.Select(GetTileIndex)
                    : BuildPathOptions(tile, step.Previous)
                        .Where(option => option.IsSelectable)
                        .Select(option => option.TileIndex);

                foreach (int next in nextIndices)
                {
                    if (next < 0 || !visited.Add((next, step.Tile)))
                        continue;

                    queue.Enqueue((next, step.Tile, step.Distance + 1));
                    if (map.Tiles[next].Type == TileType.Zone && next != startIndex &&
                        !occupied.Contains(next) && !traps.ContainsKey(next) && eligible.Add(next))
                    {
                        candidates.Add(next);
                    }
                }
            }

            return candidates;
        }

        private void BeginTrapPlacement(Player owner, CardData card, int? selectedOther)
        {
            pendingTrapPlacement = new PendingTrapPlacement(
                owner, card, selectedOther, GetTrapPlacementTiles(owner));
            Publish(GameMessageType.StateChanged);
        }

        private void SelectTrapTile(int tileIndex)
        {
            if (pendingTrapPlacement is not { } pending ||
                !pending.TileIndices.Contains(tileIndex) ||
                !GetTrapPlacementTiles(pending.Owner).Contains(tileIndex))
            {
                return;
            }

            int damage = (int)Math.Min(int.MaxValue, pending.Card.Effects
                .Where(effect => effect.Type == EffectType.Trap)
                .Sum(effect => (long)Math.Max(0, effect.Amount) * Math.Clamp(effect.Count, 0, 50)));
            if (!pending.Owner.RemoveCard(pending.Card))
                return;

            traps.Add(tileIndex, new PlacedTrap(pending.Owner.Id, damage));
            pendingTrapPlacement = null;
            Log($"{pending.Owner.Name}: {tileIndex}번 타일에 함정을 설치했습니다.");
            ResolveCardEffects(pending.Owner, pending.Card, pending.SelectedOther);

            if (CheckGameOver())
                return;
            if (pending.Owner.IsEliminated)
                EndTurn();
            else
                Publish(GameMessageType.StateChanged);
        }

        private void TriggerTrap(Player player)
        {
            int tileIndex = GetTileIndex(player.CurrentTile);
            if (player.IsEliminated || !traps.TryGetValue(tileIndex, out PlacedTrap? trap) ||
                trap.OwnerId == player.Id)
            {
                return;
            }

            traps.Remove(tileIndex);
            Log($"{player.Name}: {tileIndex}번 타일의 함정 발동!");
            ChangeHP(player, -trap.Damage);
        }

        private void ResolveCardEffects(Player owner, CardData card, int? selectedOther)
        {
            Dictionary<int, int> originalTiles = Players.ToDictionary(
                player => player.Id, player => GetTileIndex(player.CurrentTile));

            foreach (EffectData effect in card.Effects ?? new List<EffectData>())
            {
                if (effect.Type is EffectType.None or EffectType.Trap)
                    continue;

                int repeat = Math.Clamp(effect.Count, 0, 50);
                for (int i = 0; i < repeat; i++)
                {
                    if (effect.Type == EffectType.Swap && effect.Target == TargetType.All)
                    {
                        ShuffleAlivePlayerPositions();
                        continue;
                    }

                    foreach (Player target in ResolveCardTargets(owner, effect.Target, selectedOther))
                    {
                        switch (effect.Type)
                        {
                            case EffectType.Damage:
                                ChangeHP(target, -effect.Amount);
                                break;
                            case EffectType.Heal:
                                ChangeHP(target, effect.Amount);
                                break;
                            case EffectType.Teleport:
                                RelocatePlayerToRandomTile(target);
                                break;
                            case EffectType.Swap:
                                if (target.Id != owner.Id)
                                    SwapPlayerPositions(owner, target);
                                break;
                        }
                    }
                }
            }

            foreach (Player player in Players)
            {
                if (originalTiles[player.Id] != GetTileIndex(player.CurrentTile))
                    TriggerTrap(player);
            }
        }

        private List<Player> ResolveCardTargets(Player owner, TargetType target, int? selectedOther)
        {
            return target switch
            {
                TargetType.Self => owner.IsEliminated ? new() : new() { owner },
                TargetType.Other => selectedOther is int id
                    ? Players.Where(player => player.Id == id && !player.IsEliminated).ToList()
                    : new(),
                TargetType.All => Players.Where(player => !player.IsEliminated).ToList(),
                TargetType.Random => Players
                    .Where(player => player.Id != owner.Id && !player.IsEliminated)
                    .OrderBy(_ => random.Next())
                    .Take(1)
                    .ToList(),
                _ => new()
            };
        }

        private void RelocatePlayerToRandomTile(Player player)
        {
            if (CurrentStage == null || CurrentStage.Map.Tiles.Count <= 1)
                return;

            List<TileData> destinations = CurrentStage.Map.Tiles
                .Where(tile => !ReferenceEquals(tile, player.CurrentTile))
                .ToList();
            if (destinations.Count == 0)
                return;

            previousTileIndices[player.Id] = GetTileIndex(player.CurrentTile);
            player.CurrentTile = destinations[random.Next(destinations.Count)];
            Publish(GameMessageType.PlayerMoved, playerId: player.Id, value: GetTileIndex(player.CurrentTile));
        }

        private void SwapPlayerPositions(Player first, Player second)
        {
            previousTileIndices[first.Id] = GetTileIndex(first.CurrentTile);
            previousTileIndices[second.Id] = GetTileIndex(second.CurrentTile);
            (first.CurrentTile, second.CurrentTile) = (second.CurrentTile, first.CurrentTile);
            Publish(GameMessageType.PlayerMoved, playerId: first.Id, value: GetTileIndex(first.CurrentTile));
            Publish(GameMessageType.PlayerMoved, playerId: second.Id, value: GetTileIndex(second.CurrentTile));
        }

        private void ShuffleAlivePlayerPositions()
        {
            List<Player> alive = Players.Where(player => !player.IsEliminated).ToList();
            List<TileData?> tiles = alive.Select(player => player.CurrentTile).ToList();
            Dictionary<int, int> oldPositions = alive.ToDictionary(
                player => player.Id,
                player => GetTileIndex(player.CurrentTile));
            for (int index = tiles.Count - 1; index > 0; index--)
            {
                int swapIndex = random.Next(index + 1);
                (tiles[index], tiles[swapIndex]) = (tiles[swapIndex], tiles[index]);
            }

            for (int index = 0; index < alive.Count; index++)
            {
                previousTileIndices[alive[index].Id] = oldPositions[alive[index].Id];
                alive[index].CurrentTile = tiles[index];
                Publish(GameMessageType.PlayerMoved, playerId: alive[index].Id, value: GetTileIndex(tiles[index]));
            }
        }

        private CardData? DrawRandomCard()
        {
            if (CurrentStage == null)
                return null;

            List<CardEntry> available = CurrentStage.Cards
                .Where(entry => entry?.Card != null && entry.Count > 0)
                .ToList();
            long total = available.Sum(entry => (long)entry.Count);
            if (total <= 0)
                return null;

            long ticket = random.NextInt64(total);
            foreach (CardEntry entry in available)
            {
                if (ticket < entry.Count)
                    return CloneCard(entry.Card);
                ticket -= entry.Count;
            }
            return null;
        }

        private static CardData CloneCard(CardData card)
        {
            return new CardData
            {
                Name = card.Name,
                Description = card.Description,
                Usable = card.Usable || card.HasTrapEffect,
                Effects = (card.Effects ?? new List<EffectData>())
                    .Select(effect => new EffectData
                    {
                        Type = effect.Type,
                        Target = effect.Target,
                        Count = effect.Count,
                        Amount = effect.Amount
                    })
                    .ToList()
            };
        }

        private void ChangeHP(
            Player player,
            int delta,
            bool applyIncomingDamageMultiplier = true)
        {
            if (player.IsEliminated || delta == 0)
                return;

            if (delta < 0)
            {
                long damage = Math.Abs((long)delta);
                if (applyIncomingDamageMultiplier &&
                    GetCurrentSuddenDeathMilestone()?.DoublesDamage == true)
                {
                    damage *= 2;
                }

                delta = -(int)Math.Min(int.MaxValue, damage);
            }
            else
            {
                int healReduction = GetCurrentSuddenDeathMilestone()?.HealReductionPercent ?? 0;
                delta = (int)Math.Floor(delta * (100 - healReduction) / 100.0);
                if (delta <= 0)
                {
                    if (healReduction >= 100)
                        Log($"{player.Name}: ROUND {CurrentRound}부터 회복 효과가 비활성화됩니다.");
                    return;
                }
            }

            int oldHp = player.HP;
            if (delta < 0)
                player.TakeDamage(-delta);
            else
                player.Heal(delta);

            int change = player.HP - oldHp;
            if (change == 0)
                return;

            Log($"{player.Name}: HP {change:+0;-0}");
            if (player.IsEliminated)
                Log($"{player.Name} 탈락!");
            Publish(GameMessageType.StateChanged, playerId: player.Id, value: player.HP);
        }

        private SuddenDeathMilestone? GetCurrentSuddenDeathMilestone()
        {
            return SuddenDeathMilestones
                .LastOrDefault(milestone => milestone.Round <= CurrentRound);
        }

        private void EndTurn()
        {
            if (!IsGameRunning || CheckGameOver())
                return;

            IsMoving = false;
            IsWaitingForPath = false;
            pendingTeleportPlayer = null;
            pendingTeleportSourceTile = -1;
            pendingCardTarget = null;
            pendingTrapPlacement = null;
            RemainingMoves = 0;
            HasRolledThisTurn = false;
            botUsedCardThisTurn = false;

            while (IsGameRunning)
            {
                CurrentPlayerIndex++;
                if (CurrentPlayerIndex >= turnOrder.Count)
                {
                    CurrentPlayerIndex = 0;
                    CurrentRound++;
                    if (CurrentRound > MaxRound)
                    {
                        EndGameByHP();
                        return;
                    }

                    if (CurrentRound >= SuddenDeathRound && ApplySuddenDeathMilestone())
                    {
                        if (CheckGameOver())
                            return;
                    }
                }

                Player next = CurrentPlayer;
                if (next.IsEliminated)
                    continue;

                if (prisonTurns[next.Id] > 0)
                {
                    prisonTurns[next.Id]--;
                    Log($"{next.Name}: 감옥으로 턴을 건너뜁니다.");
                    continue;
                }

                Log($"{next.Name} 턴 시작");
                Publish(GameMessageType.StateChanged);
                return;
            }
        }

        private bool ApplySuddenDeathMilestone()
        {
            SuddenDeathMilestone? milestone = SuddenDeathMilestones
                .FirstOrDefault(item => item.Round == CurrentRound);
            if (milestone == null || !appliedSuddenDeathMilestones.Add(CurrentRound))
                return false;

            Log($"ROUND {CurrentRound}: 전체 플레이어 HP -{milestone.GlobalHpLoss}");
            foreach (Player player in Players.Where(player => !player.IsEliminated).ToList())
                ChangeHP(player, -milestone.GlobalHpLoss, applyIncomingDamageMultiplier: false);

            return true;
        }

        private bool CheckGameOver()
        {
            if (!IsGameRunning)
                return true;

            List<Player> alive = Players.Where(player => !player.IsEliminated).ToList();
            if (alive.Count > 1)
                return false;

            EndGame(alive.SingleOrDefault());
            return true;
        }

        private void EndGameByHP()
        {
            int highestHp = Players.Max(player => player.HP);
            List<Player> leaders = Players.Where(player => player.HP == highestHp).ToList();
            EndGame(leaders.Count == 1 ? leaders[0] : null);
        }

        private void EndGame(Player? winner)
        {
            if (!IsGameRunning)
                return;

            IsGameRunning = false;
            IsMoving = false;
            IsWaitingForPath = false;
            pendingTeleportPlayer = null;
            pendingCardTarget = null;
            pendingTrapPlacement = null;
            RemainingMoves = 0;
            HasRolledThisTurn = false;
            botUsedCardThisTurn = false;
            string message = winner == null
                ? "게임 종료: 공동 결과"
                : $"{winner.Name} 승리!";
            Log(message);
            Publish(GameMessageType.GameEnded, winnerId: winner?.Id, text: message);
        }

        private string GetTileLabel(TileData tile)
        {
            if (ReferenceEquals(tile, CurrentStage?.Map.Start))
                return "START";

            return tile.Type switch
            {
                TileType.Damage => "DAMAGE",
                TileType.Heal => "HEAL",
                TileType.Card => "CARD",
                TileType.Prison => "PRISON",
                TileType.Teleport => "TELEPORT",
                TileType.Hole => "HOLE",
                _ => string.Empty
            };
        }

        private int GetTileIndex(TileData? tile)
        {
            if (tile == null || CurrentStage == null)
                return -1;

            int index = CurrentStage.Map.Tiles.FindIndex(candidate => ReferenceEquals(candidate, tile));
            return index >= 0
                ? index
                : CurrentStage.Map.Tiles.FindIndex(candidate => candidate.Position == tile.Position);
        }

        private GameStateSnapshot CreateSnapshot()
        {
            return new GameStateSnapshot
            {
                Players = Players.Select(player => new GamePlayerSnapshot
                {
                    Id = player.Id,
                    Name = player.Name,
                    HP = player.HP,
                    MaxHP = player.MaxHP,
                    TileIndex = GetTileIndex(player.CurrentTile),
                    PrisonTurns = prisonTurns.TryGetValue(player.Id, out int turns) ? turns : 0,
                    IsEliminated = player.IsEliminated,
                    IsBot = player.IsBot,
                    Cards = player.Cards.Select(CloneCard).ToList()
                }).ToList(),
                TurnOrder = turnOrder.ToList(),
                CurrentPlayerId = CurrentPlayerId,
                CurrentRound = CurrentRound,
                MaximumRound = MaxRound,
                IsSuddenDeath = CurrentRound >= SuddenDeathRound,
                RemainingMoves = RemainingMoves,
                IsGameRunning = IsGameRunning,
                IsMoving = IsMoving,
                HasRolledThisTurn = HasRolledThisTurn,
                IsWaitingForPath = IsWaitingForPath,
                IsWaitingForTeleport = IsWaitingForTeleport,
                IsWaitingForCardTarget = IsWaitingForCardTarget,
                TrapPlacementTiles = pendingTrapPlacement?.TileIndices.ToList() ?? new(),
                TrappedTiles = traps.Keys.ToList(),

                Traps = traps.Select(entry => new TrapSnapshot
                {
                    TileIndex = entry.Key,
                    OwnerId = entry.Value.OwnerId,
                    Damage = entry.Value.Damage
                }).ToList()
            };
        }

        private void Publish(
            GameMessageType type,
            string text = "",
            int playerId = -1,
            int value = 0,
            int? winnerId = null,
            int cardIndex = -1,
            bool isImmediateCard = false,
            List<int>? optionIndices = null,
            List<PathChoiceOption>? pathOptions = null)
        {
            if (disposed)
                return;

            connector.Fire(GameConnectorNames.MainGame, new GameManagerMessage
            {
                Type = type,
                State = CreateSnapshot(),
                Text = text,
                PlayerId = playerId,
                Value = value,
                WinnerId = winnerId,
                CardIndex = cardIndex,
                IsImmediateCard = isImmediateCard,
                OptionIndices = optionIndices ?? new List<int>(),
                PathOptions = pathOptions ?? new List<PathChoiceOption>()
            });
        }

        private void Log(string message)
        {
            Publish(GameMessageType.Log, text: message);
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            connector.Destroy();
        }
    }
}
