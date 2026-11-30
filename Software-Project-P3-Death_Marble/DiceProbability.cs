using System;
namespace Software_Project_P3_Death_Marble;

internal static class DiceProbability
{
    public static double PreferredChance(int hp, int maxHP) =>
        1.0 / 6 + (0.5 - 1.0 / 6) * Math.Clamp((double)hp / Math.Max(1, maxHP), 0, 1);

    public static double[] GetDistribution(int preferred, int hp, int maxHP)
    {
        preferred = Math.Clamp(preferred, 1, 6);
        double preferredChance = PreferredChance(hp, maxHP);
        double remainingChance = 1 - preferredChance;
        double[] probabilities = new double[6];
        probabilities[preferred - 1] = preferredChance;

        double totalWeight = 0;
        for (int number = 1; number <= 6; number++)
        {
            if (number != preferred)
                totalWeight += 6 - Math.Abs(number - preferred);
        }

        double averageAlternativeChance = remainingChance / 5;
        double[] weightedChances = new double[6];
        double highestWeightedChance = 0;
        for (int number = 1; number <= 6; number++)
        {
            if (number == preferred)
                continue;

            int weight = 6 - Math.Abs(number - preferred);
            double weightedChance = remainingChance * weight / totalWeight;
            weightedChances[number - 1] = weightedChance;
            highestWeightedChance = Math.Max(highestWeightedChance, weightedChance);
        }

        // Keep every other outcome below the preferred outcome, including at low HP.
        double preferredGap = hp <= 0
            ? 0
            : Math.Min(0.001, (6 * preferredChance - 1) / 10);
        double alternativeCap = preferredChance - preferredGap;
        double scale = highestWeightedChance > alternativeCap &&
                       highestWeightedChance > averageAlternativeChance
            ? (alternativeCap - averageAlternativeChance) /
              (highestWeightedChance - averageAlternativeChance)
            : 1;

        for (int number = 1; number <= 6; number++)
        {
            if (number != preferred)
            {
                probabilities[number - 1] = averageAlternativeChance +
                    scale * (weightedChances[number - 1] - averageAlternativeChance);
            }
        }

        return probabilities;
    }

    public static int Roll(Random random, int preferred, int hp, int maxHP)
    {
        preferred = Math.Clamp(preferred, 1, 6);
        double[] probabilities = GetDistribution(preferred, hp, maxHP);
        double roll = random.NextDouble();
        double cumulativeChance = 0;

        for (int number = 1; number <= 6; number++)
        {
            cumulativeChance += probabilities[number - 1];
            if (roll < cumulativeChance)
                return number;
        }

        return 6;
    }
}
