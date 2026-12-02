using System;
using System.Collections.Generic;

namespace Software_Project_P3_Death_Marble
{
    internal static class GameConnectorNames
    {
        public const string Bus = "deathMarbleGameBus";
        public const string GameManager = "GameManager";
        public const string MainGame = "MainGame";
    }

    internal enum GameCommandType
    {
        Initialize,
        RollDice,
        AdvanceMovement,
        SelectPath,
        SelectTeleportDestination,
        UseCard,
        SelectCardTarget,
        CancelCardTarget,
        SelectTrapTile,
        AdvanceBotTurn
    }

    internal sealed class GameCommand
    {
        public GameCommandType Type { get; set; }
        public StageData? Stage { get; set; }
        public List<int> TurnOrder { get; set; } = new();
        public int BotCount { get; set; }
        public int? PreferredDiceNumber { get; set; }
        public int Index { get; set; } = -1;
        public int TileIndex { get; set; } = -1;
        public int PlayerId { get; set; } = -1;
    }

    internal enum GameMessageType
    {
        StateChanged,
        Log,
        DiceRolled,
        PlayerMoved,
        MovementFinished,
        PathSelectionRequired,
        TeleportSelectionRequired,
        CardTargetSelectionRequired,
        GameEnded,
        Error
    }

    internal enum PathDirection
    {
        None,
        Up,
        Down,
        Left,
        Right
    }

    internal sealed class PathChoiceOption
    {
        public int PathIndex { get; set; }
        public int TileIndex { get; set; } = -1;
        public PathDirection Direction { get; set; }
        public int Weight { get; set; }
        public bool IsPreviousTile { get; set; }
        public bool HasCardinalDirection { get; set; }
        public bool IsDirectionUnique { get; set; }
        public bool IsSelectable { get; set; }
        public bool IsRecommended { get; set; }
    }

    internal sealed class GameManagerMessage
    {
        public GameMessageType Type { get; set; }
        public GameStateSnapshot? State { get; set; }
        public string Text { get; set; } = string.Empty;
        public int PlayerId { get; set; } = -1;
        public int Value { get; set; }
        public int? WinnerId { get; set; }
        public int CardIndex { get; set; } = -1;
        public bool IsImmediateCard { get; set; }
        public List<int> OptionIndices { get; set; } = new();
        public List<PathChoiceOption> PathOptions { get; set; } = new();
    }

    internal sealed class GameStateSnapshot
    {
        public List<GamePlayerSnapshot> Players { get; set; } = new();
        public List<int> TurnOrder { get; set; } = new();
        public int CurrentPlayerId { get; set; } = -1;
        public int CurrentRound { get; set; } = 1;
        public int MaximumRound { get; set; }
        public bool IsSuddenDeath { get; set; }
        public int RemainingMoves { get; set; }
        public bool IsGameRunning { get; set; }
        public bool IsMoving { get; set; }
        public bool HasRolledThisTurn { get; set; }
        public bool IsWaitingForPath { get; set; }
        public bool IsWaitingForTeleport { get; set; }
        public bool IsWaitingForCardTarget { get; set; }
        public List<int> TrapPlacementTiles { get; set; } = new();
        public List<int> TrappedTiles { get; set; } = new();
        public List<TrapSnapshot> Traps { get; set; } = new();
    }

    internal sealed class GamePlayerSnapshot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int HP { get; set; }
        public int MaxHP { get; set; }
        public int TileIndex { get; set; } = -1;
        public int PrisonTurns { get; set; }
        public bool IsEliminated { get; set; }
        public bool IsBot { get; set; }
        public List<CardData> Cards { get; set; } = new();
    }
    internal sealed class TrapSnapshot
    {
        public int TileIndex { get; set; }

        public int OwnerId { get; set; }

        public int Damage { get; set; }
    }
}
