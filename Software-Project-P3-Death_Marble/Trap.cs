namespace Software_Project_P3_Death_Marble
{
    internal sealed class Trap
    {
        public int OwnerId { get; }

        public int TileIndex { get; }

        public int Damage { get; }

        public Trap(int ownerId, int tileIndex, int damage)
        {
            OwnerId = ownerId;
            TileIndex = tileIndex;
            Damage = damage;
        }
    }
}
