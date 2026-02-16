using System.Collections.Concurrent;

namespace Risk.Dice;

public static class MinimumAttackerWinCache
{
    /// <summary>
    /// For a particular game, <see cref="RoundConfig"/> and <see cref="BalanceConfig"/>
    /// will not change, so this is effectively an (int, DiceAugment) key. This should
    /// result in very efficient lookups for the vast majority of rolls throughout the game,
    /// as a single attack early against a particular stack of defenders (say, one) will
    /// provide an O(1) solution for that defender stack size for the remainder of the game.
    /// </summary>
    private static readonly ConcurrentDictionary<(
        int defenders,
        RoundConfig round,
        BalanceConfig balance), int> Cache
        = [];

    /// <summary>
    /// Gets the minimum number of attackers required to destroy the defending troops with 100% certainty
    /// if such a solution exists. 
    /// </summary>
    /// <exception cref="ArgumentNullException">Only supports balanced blitz; balanceConfig required.</exception>
    public static int? Get(int defenders, RoundConfig roundConfig, BalanceConfig balanceConfig)
    {
        // True random not supported
        if (balanceConfig == null)
        {
            throw new ArgumentNullException(nameof(balanceConfig), 
                "MinWinAttackerCache requires Balanced Blitz configuration.");
        }
        
        // RoundConfig must be augmented, we'll need the attacking/defending DiceAugments
        if (roundConfig.AppliedAttackDiceAugment is null ||
            roundConfig.AppliedDefenseDiceAugment is null)
        {
            throw new ArgumentException("RoundConfig must be augmented.");
        }

        // Avoid trivial case
        if (defenders <= 0)
        {
            return 1;
        }

        return Cache.TryGetValue((defenders, roundConfig, balanceConfig), out var minimumAttackers)
            ? minimumAttackers
            : Compute(defenders, roundConfig, balanceConfig);

    }

    /// <summary>
    /// Populate the cache for 1..maxDefenders under a particular balanced-blitz setting.
    /// Builds a single WinChanceInfo table and scans each column once.
    /// </summary>
    private static int? Compute(int maxDefenders, RoundConfig roundConfig, BalanceConfig balanceConfig)
    {
        // Certain dice augments need more or fewer attacking dice to find a 100% win probability
        var multiplier = GetMaxAttackerMultiplier(
            roundConfig.AppliedAttackDiceAugment.Value,
            roundConfig.AppliedDefenseDiceAugment.Value);
        var maxAttackers = (int)Math.Ceiling(multiplier * maxDefenders) + 10;
        
        // Calculate the solution using the existing WinChanceInfo logic
        var winChanceInfo = WinChanceCache.Get(Math.Max(maxAttackers, maxDefenders) + 1, roundConfig, balanceConfig);
        winChanceInfo.Calculate();
        
        // Populate the cache until the winning percentage drops below zero
        int? minimumAttackers = null;
        for (var d = 1; d <= maxDefenders; d++)
        {
            // Short-circuit if no solutions exist or if we've already calculated the solution
            if (winChanceInfo.WinChances[maxAttackers, d] < 1.0f - 1e-6f)
            {
                continue;
            }

            // Protects against refactoring that no longer uses the Cache.Get pattern
            if (Cache.TryGetValue((d, roundConfig, balanceConfig), out var attackers))
            {
                if (d == maxDefenders)
                {
                    return attackers;
                }

                continue;
            }
            
            // Work up from the fewest available attacking troops.
            // Guaranteed success will never occur with fewer than two troops (zombies).
            // TODO: binary search
            for (var a = 1; a <= maxAttackers; a++)
            {
                if (winChanceInfo.WinChances[a, d] >= 1.0f - 1e-6f)
                {
                    _ = Cache.TryAdd((d, roundConfig, balanceConfig), a);
                    if (d == maxDefenders)
                    {
                        return a;
                    }
                    
                    break;
                }
            }
        }
        
        // Fail-safe, current behavior
        if (minimumAttackers == null && maxDefenders > 0 
                                     && winChanceInfo.WinChances[maxAttackers, maxDefenders] >= 1.0f)
        {
            return maxAttackers;
        }

        return minimumAttackers;
    }

    private static double GetMaxAttackerMultiplier(DiceAugment attackDiceAugment, DiceAugment defenseDiceAugment)
    {
        
        var multiplier = 1.0;

        if (defenseDiceAugment.HasFlag(DiceAugment.OnCapital))
        {
            multiplier += 1.0;
        }

        if (defenseDiceAugment.HasFlag(DiceAugment.IsBehindWall))
        {
            multiplier += 1.0;
        }

        if (defenseDiceAugment.HasFlag(DiceAugment.IsZombie))
        {
            multiplier -= 0.5;
        }

        if (attackDiceAugment.HasFlag(DiceAugment.IsZombie))
        {
            multiplier += 0.5;
        }

        // Floor so we don't go below 1x
        return Math.Max(multiplier, 1.0); 
    }
}