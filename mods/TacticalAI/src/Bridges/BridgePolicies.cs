using System;
using System.Collections.Generic;

namespace SprocketTacticalAI;

/// <summary>
/// Expedition boss character identities exposed by <c>SprocketExpedition.Game.CampaignBossTactics</c>.
/// </summary>
public enum ExpeditionBossKind
{
    None = 0,
    Fortress = 1,
    Hunter = 2,
    Battery = 3,
    Veteran = 4
}

/// <summary>
/// Pure tactical guidance derived from an Expedition boss character.
/// </summary>
public readonly record struct BossTacticalGuidance(
    ExpeditionBossKind BossKind,
    bool IsBossUnit,
    bool DeferToExpeditionNative,
    bool HoldDugInPosition,
    bool KeepMaxRangeAndRetreat,
    bool HuntPlayerWithEscorts,
    bool AllowAdvance,
    bool ForceStopToFire,
    float PreferredMinRangeM,
    float PreferredMaxRangeM);

/// <summary>
/// Pure, Unity-free policies for optional mod bridges (smart ammo switching and Expedition boss handoff).
/// Compiled both inside <c>SprocketTacticalAI</c> (<c>net6.0</c>) and <c>SprocketTacticalAI.Tests</c> (<c>net8.0</c>).
/// </summary>
public static class BridgePolicies
{
    /// <summary>
    /// Classifies an Expanded Ballistics round using its profile id, HUD code, and display label.
    /// </summary>
    public static TacticalAmmoKind ClassifyAmmo(string? profileId, string? code, string? label)
    {
        var fromCode = ClassifyToken(code);
        if (fromCode != TacticalAmmoKind.Unknown) return fromCode;

        var fromProfile = ClassifyToken(profileId);
        if (fromProfile != TacticalAmmoKind.Unknown) return fromProfile;

        return ClassifyToken(label);
    }

    private static TacticalAmmoKind ClassifyToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return TacticalAmmoKind.Unknown;
        var upper = raw.Trim().ToUpperInvariant();

        // Check guided missiles first so "atgm_tandem" / "GLATGM" stays Atgm rather than ChemicalHeat.
        if (upper.Contains("ATGM", StringComparison.Ordinal) ||
            upper.Contains("GLATGM", StringComparison.Ordinal) ||
            upper.Contains("MISSILE", StringComparison.Ordinal))
            return TacticalAmmoKind.Atgm;

        // Check kinetic sub-types BEFORE "HE" so "APHE" stays Kinetic rather than HighExplosive.
        if (upper.Contains("APFSDS", StringComparison.Ordinal) ||
            upper.Contains("APDS", StringComparison.Ordinal) ||
            upper.Contains("APCBC", StringComparison.Ordinal) ||
            upper.Contains("APCR", StringComparison.Ordinal) ||
            upper.Contains("APHE", StringComparison.Ordinal) ||
            upper.Contains("STOCK", StringComparison.Ordinal) ||
            upper.Contains("VANILLA", StringComparison.Ordinal))
            return TacticalAmmoKind.Kinetic;

        // Check shaped-charge chemical rounds BEFORE generic "HE" so "HEAT" / "HEAT-FS" stays ChemicalHeat.
        if (upper.Contains("HEAT", StringComparison.Ordinal) ||
            upper.Contains("TANDEM", StringComparison.Ordinal))
            return TacticalAmmoKind.ChemicalHeat;

        if (upper.Contains("HESH", StringComparison.Ordinal) ||
            upper.Contains("FRAG", StringComparison.Ordinal) ||
            ContainsStandaloneHe(upper))
            return TacticalAmmoKind.HighExplosive;

        if (ContainsStandaloneAp(upper))
            return TacticalAmmoKind.Kinetic;

        return TacticalAmmoKind.Unknown;
    }

    private static bool ContainsStandaloneHe(string upper)
    {
        if (upper == "HE") return true;
        for (int i = 0; i <= upper.Length - 2; i++)
        {
            if (upper[i] != 'H' || upper[i + 1] != 'E') continue;
            bool leftOk = i == 0 || !char.IsLetter(upper[i - 1]);
            bool rightOk = i + 2 >= upper.Length || !char.IsLetter(upper[i + 2]);
            if (leftOk && rightOk) return true;
        }
        return false;
    }

    private static bool ContainsStandaloneAp(string upper)
    {
        if (upper == "AP") return true;
        for (int i = 0; i <= upper.Length - 2; i++)
        {
            if (upper[i] != 'A' || upper[i + 1] != 'P') continue;
            bool leftOk = i == 0 || !char.IsLetter(upper[i - 1]);
            bool rightOk = i + 2 >= upper.Length || !char.IsLetter(upper[i + 2]);
            if (leftOk && rightOk) return true;
        }
        return false;
    }

    /// <summary>
    /// Selects the best available profileId from a carried mix for <paramref name="desiredKind"/>.
    /// Returns <c>null</c> if <paramref name="currentNextProfileId"/> is already stocked and satisfies
    /// <paramref name="desiredKind"/>, if current is stocked and no desired round has rounds left, or if all stock is empty.
    /// When <paramref name="currentNextProfileId"/> is empty/missing or has 0 rounds, falls back to the best stocked round.
    /// </summary>
    public static string? SelectNextAmmo(
        IReadOnlyList<(string ProfileId, string Code, string Label, int Rounds)> carried,
        string? currentNextProfileId,
        TacticalAmmoKind desiredKind)
    {
        if (carried == null || carried.Count == 0) return null;

        bool currentStocked = false;
        TacticalAmmoKind currentKind = TacticalAmmoKind.Unknown;
        if (!string.IsNullOrEmpty(currentNextProfileId))
        {
            for (int i = 0; i < carried.Count; i++)
            {
                var entry = carried[i];
                if (!string.Equals(entry.ProfileId, currentNextProfileId, StringComparison.Ordinal)) continue;
                if (entry.Rounds > 0)
                {
                    currentStocked = true;
                    currentKind = ClassifyAmmo(entry.ProfileId, entry.Code, entry.Label);
                }
                break;
            }
        }

        // No-op when the already queued next-load round is stocked and matches the desired category.
        if (currentStocked && desiredKind != TacticalAmmoKind.Unknown && currentKind == desiredKind)
            return null;

        // 1. Direct match with available rounds.
        if (desiredKind != TacticalAmmoKind.Unknown)
        {
            for (int i = 0; i < carried.Count; i++)
            {
                var entry = carried[i];
                if (entry.Rounds <= 0 || string.IsNullOrEmpty(entry.ProfileId)) continue;
                if (ClassifyAmmo(entry.ProfileId, entry.Code, entry.Label) == desiredKind)
                {
                    return string.Equals(entry.ProfileId, currentNextProfileId, StringComparison.Ordinal)
                        ? null
                        : entry.ProfileId;
                }
            }
        }

        // If desired kind is out of stock (or Unknown), keep a stocked current selection rather than thrashing.
        if (currentStocked) return null;

        // 2. Empty-stock fallback when current selection has 0 rounds (or none selected): pick best available kind.
        ReadOnlySpan<TacticalAmmoKind> fallbackOrder = desiredKind switch
        {
            TacticalAmmoKind.HighExplosive => new[]
            {
                TacticalAmmoKind.ChemicalHeat, TacticalAmmoKind.Kinetic, TacticalAmmoKind.Atgm, TacticalAmmoKind.HighExplosive
            },
            TacticalAmmoKind.ChemicalHeat => new[]
            {
                TacticalAmmoKind.Kinetic, TacticalAmmoKind.Atgm, TacticalAmmoKind.HighExplosive, TacticalAmmoKind.ChemicalHeat
            },
            TacticalAmmoKind.Atgm => new[]
            {
                TacticalAmmoKind.Kinetic, TacticalAmmoKind.ChemicalHeat, TacticalAmmoKind.HighExplosive, TacticalAmmoKind.Atgm
            },
            _ => new[]
            {
                TacticalAmmoKind.Kinetic, TacticalAmmoKind.ChemicalHeat, TacticalAmmoKind.Atgm, TacticalAmmoKind.HighExplosive
            }
        };

        for (int f = 0; f < fallbackOrder.Length; f++)
        {
            var kind = fallbackOrder[f];
            for (int i = 0; i < carried.Count; i++)
            {
                var entry = carried[i];
                if (entry.Rounds <= 0 || string.IsNullOrEmpty(entry.ProfileId)) continue;
                if (ClassifyAmmo(entry.ProfileId, entry.Code, entry.Label) == kind)
                    return entry.ProfileId;
            }
        }

        // 3. Final fallback: any carried entry with Rounds > 0 (e.g. unrecognized custom shell name).
        for (int i = 0; i < carried.Count; i++)
        {
            var entry = carried[i];
            if (entry.Rounds > 0 && !string.IsNullOrEmpty(entry.ProfileId))
                return entry.ProfileId;
        }

        return null;
    }

    /// <summary>
    /// Parses a <c>CampaignBossTactics.Character</c> name (or stringified enum) into <see cref="ExpeditionBossKind"/>.
    /// </summary>
    public static ExpeditionBossKind ParseBossKind(string? characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName)) return ExpeditionBossKind.None;
        var trimmed = characterName.Trim();
        if (trimmed.StartsWith("The ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed.Substring(4).Trim();

        if (Enum.TryParse<ExpeditionBossKind>(trimmed, ignoreCase: true, out var parsed) &&
            Enum.IsDefined(typeof(ExpeditionBossKind), parsed))
            return parsed;

        return ExpeditionBossKind.None;
    }

    /// <summary>
    /// Returns true when <c>SprocketTacticalAI</c> should leave an active Expedition Boss hull under
    /// Expedition's native <c>CampaignBossTactics</c> / <c>CampaignEnemyHunt</c> character loop rather
    /// than overriding it with standard squad doctrine.
    /// </summary>
    public static bool ShouldDeferUnitToExpeditionBoss(ExpeditionBossKind bossKind, bool isActiveBossUnit) =>
        isActiveBossUnit && bossKind is ExpeditionBossKind.Fortress or ExpeditionBossKind.Hunter or ExpeditionBossKind.Battery;

    /// <summary>
    /// Computes specialized tactical rules for an Expedition Boss (or its escorts) so <c>Fortress</c> holds dug-in,
    /// <c>Battery</c> keeps maximum range and retreats when closed on, and <c>Hunter</c> aggressively hunts the player.
    /// </summary>
    public static BossTacticalGuidance EvaluateBossPolicy(
        ExpeditionBossKind bossKind,
        bool isActiveBossUnit,
        bool isBossEscort)
    {
        if (bossKind == ExpeditionBossKind.None || (!isActiveBossUnit && !isBossEscort))
        {
            return new BossTacticalGuidance(
                BossKind: ExpeditionBossKind.None,
                IsBossUnit: false,
                DeferToExpeditionNative: false,
                HoldDugInPosition: false,
                KeepMaxRangeAndRetreat: false,
                HuntPlayerWithEscorts: false,
                AllowAdvance: true,
                ForceStopToFire: false,
                PreferredMinRangeM: 0f,
                PreferredMaxRangeM: 0f);
        }

        bool defer = ShouldDeferUnitToExpeditionBoss(bossKind, isActiveBossUnit);

        return bossKind switch
        {
            ExpeditionBossKind.Fortress => new BossTacticalGuidance(
                BossKind: ExpeditionBossKind.Fortress,
                IsBossUnit: isActiveBossUnit,
                DeferToExpeditionNative: defer,
                HoldDugInPosition: isActiveBossUnit,
                KeepMaxRangeAndRetreat: false,
                HuntPlayerWithEscorts: false,
                AllowAdvance: !isActiveBossUnit,
                ForceStopToFire: true,
                PreferredMinRangeM: isActiveBossUnit ? 350f : 220f,
                PreferredMaxRangeM: isActiveBossUnit ? 900f : 650f),

            ExpeditionBossKind.Battery => new BossTacticalGuidance(
                BossKind: ExpeditionBossKind.Battery,
                IsBossUnit: isActiveBossUnit,
                DeferToExpeditionNative: defer,
                HoldDugInPosition: false,
                KeepMaxRangeAndRetreat: true,
                HuntPlayerWithEscorts: false,
                AllowAdvance: false,
                ForceStopToFire: true,
                PreferredMinRangeM: isActiveBossUnit ? 600f : 420f,
                PreferredMaxRangeM: isActiveBossUnit ? 1400f : 1100f),

            ExpeditionBossKind.Hunter => new BossTacticalGuidance(
                BossKind: ExpeditionBossKind.Hunter,
                IsBossUnit: isActiveBossUnit,
                DeferToExpeditionNative: defer,
                HoldDugInPosition: false,
                KeepMaxRangeAndRetreat: false,
                HuntPlayerWithEscorts: true,
                AllowAdvance: true,
                ForceStopToFire: false,
                PreferredMinRangeM: isActiveBossUnit ? 140f : 180f,
                PreferredMaxRangeM: isActiveBossUnit ? 450f : 550f),

            ExpeditionBossKind.Veteran => new BossTacticalGuidance(
                BossKind: ExpeditionBossKind.Veteran,
                IsBossUnit: isActiveBossUnit,
                DeferToExpeditionNative: false,
                HoldDugInPosition: false,
                KeepMaxRangeAndRetreat: false,
                HuntPlayerWithEscorts: false,
                AllowAdvance: true,
                ForceStopToFire: false,
                PreferredMinRangeM: 250f,
                PreferredMaxRangeM: 700f),

            _ => new BossTacticalGuidance(
                BossKind: ExpeditionBossKind.None,
                IsBossUnit: false,
                DeferToExpeditionNative: false,
                HoldDugInPosition: false,
                KeepMaxRangeAndRetreat: false,
                HuntPlayerWithEscorts: false,
                AllowAdvance: true,
                ForceStopToFire: false,
                PreferredMinRangeM: 0f,
                PreferredMaxRangeM: 0f)
        };
    }

    /// <summary>
    /// Returns true if the scene name or path belongs to Sprocket's Sandbox proving grounds
    /// (e.g. "Sandbox" or "Sandbox (Low performance)").
    /// </summary>
    public static bool IsSandboxScene(string? sceneName, string? scenePath)
    {
        if (!string.IsNullOrWhiteSpace(sceneName) &&
            sceneName.IndexOf("Sandbox", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (!string.IsNullOrWhiteSpace(scenePath) &&
            scenePath.IndexOf("Sandbox", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return false;
    }

    /// <summary>
    /// Evaluates whether a running <c>ScenarioGameMode</c> is an actual combat Scenario mission
    /// (<c>SupportedGameModes.Mission == 2</c>) rather than Sandbox proving grounds (<c>SupportedGameModes.Sandbox == 1</c>)
    /// or Expedition's tank designer test mode.
    /// </summary>
    public static bool IsCombatScenario(
        int scenarioModeValue,
        int? setupContextModeValue,
        bool isExpeditionSession,
        bool hasDesignerCore,
        string? sceneName,
        string? scenePath)
    {
        const int SupportedModeMission = 2;
        if (isExpeditionSession) return false;
        if (hasDesignerCore) return false;
        if (IsSandboxScene(sceneName, scenePath)) return false;
        if (scenarioModeValue != SupportedModeMission) return false;
        if (setupContextModeValue.HasValue && setupContextModeValue.Value != SupportedModeMission) return false;
        return true;
    }

    /// <summary>
    /// Ensures Expedition's camera-height observer override only raises (never lowers) an AI commander's
    /// native cupola eye height — e.g. when the player scoped in and sampled 0.14 m above hull.
    /// </summary>
    public static bool ShouldSubstituteElevatedObserverY(float nativeEyeY, float candidateObserverY)
    {
        return float.IsFinite(nativeEyeY)
            && float.IsFinite(candidateObserverY)
            && candidateObserverY > nativeEyeY + 0.05f;
    }

    /// <summary>
    /// Proportionally clamps an over-capacity AI ammunition mix down to <paramref name="maxCapacity"/>
    /// while preserving load order and guaranteeing at least 1 round of each active shell type (up to <paramref name="maxCapacity"/>).
    /// </summary>
    public static List<(string ProfileId, int Count)> ClampAmmoMixToCapacity(
        IReadOnlyList<(string ProfileId, int Count)> entries,
        int maxCapacity)
    {
        var result = new List<(string ProfileId, int Count)>();
        if (entries == null || entries.Count == 0 || maxCapacity <= 0)
            return result;

        var active = new List<(string ProfileId, int Count)>(Math.Min(entries.Count, 8));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int total = 0;
        for (int i = 0; i < entries.Count && active.Count < 8; i++)
        {
            var e = entries[i];
            if (e.Count <= 0 || string.IsNullOrWhiteSpace(e.ProfileId) || !seen.Add(e.ProfileId))
                continue;
            active.Add(e);
            total += e.Count;
        }

        if (active.Count == 0)
            return result;
        if (total <= maxCapacity)
            return active;

        int keptTypes = Math.Min(active.Count, maxCapacity);
        var counts = new int[keptTypes];
        int remainingBudget = maxCapacity;
        int remainingExcessTotal = 0;

        for (int i = 0; i < keptTypes; i++)
        {
            counts[i] = 1;
            remainingBudget--;
            remainingExcessTotal += Math.Max(0, active[i].Count - 1);
        }

        if (remainingBudget > 0 && remainingExcessTotal > 0)
        {
            var remainders = new (int Index, double Frac)[keptTypes];
            int distributed = 0;
            for (int i = 0; i < keptTypes; i++)
            {
                int room = Math.Max(0, active[i].Count - 1);
                double exact = (double)remainingBudget * room / remainingExcessTotal;
                int whole = Math.Min(room, (int)Math.Floor(exact));
                counts[i] += whole;
                distributed += whole;
                remainders[i] = (i, exact - whole);
            }

            int leftover = remainingBudget - distributed;
            if (leftover > 0)
            {
                Array.Sort(remainders, (a, b) =>
                {
                    int cmp = b.Frac.CompareTo(a.Frac);
                    return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
                });

                for (int r = 0; r < remainders.Length && leftover > 0; r++)
                {
                    int idx = remainders[r].Index;
                    if (counts[idx] < active[idx].Count)
                    {
                        counts[idx]++;
                        leftover--;
                    }
                }
            }
        }

        for (int i = 0; i < keptTypes; i++)
        {
            if (counts[i] > 0)
                result.Add((active[i].ProfileId, counts[i]));
        }

        return result;
    }

    /// <summary>
    /// Replaces disallowed or missing shell profile IDs in an AI cannon's ammunition mix with the best
    /// allowed profile of the same <see cref="TacticalAmmoKind"/> (or <c>"vanilla"</c> fallback), merging duplicates.
    /// </summary>
    public static List<(string ProfileId, int Count)> SanitizeAmmoMixProfiles(
        IReadOnlyList<(string ProfileId, int Count)> entries,
        Func<string, bool> isProfileAllowed,
        IReadOnlyList<(string ProfileId, string Behavior, string Label)> allowedCatalog,
        out bool changed)
    {
        changed = false;
        var merged = new List<(string ProfileId, int Count)>();
        if (entries == null || entries.Count == 0)
            return merged;

        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Count <= 0 || string.IsNullOrWhiteSpace(entry.ProfileId))
                continue;

            string chosenId = entry.ProfileId;
            if (!isProfileAllowed(chosenId))
            {
                changed = true;
                var desiredKind = ClassifyAmmo(chosenId, null, chosenId);
                chosenId = "vanilla";

                if (allowedCatalog != null && desiredKind != TacticalAmmoKind.Unknown)
                {
                    for (int c = 0; c < allowedCatalog.Count; c++)
                    {
                        var cand = allowedCatalog[c];
                        if (string.IsNullOrWhiteSpace(cand.ProfileId) || !isProfileAllowed(cand.ProfileId))
                            continue;
                        if (ClassifyAmmo(cand.ProfileId, cand.Behavior, cand.Label) == desiredKind)
                        {
                            chosenId = cand.ProfileId;
                            break;
                        }
                    }
                }
            }

            if (indexById.TryGetValue(chosenId, out int existingIdx))
            {
                if (!string.Equals(chosenId, entry.ProfileId, StringComparison.Ordinal) || i != existingIdx)
                    changed = true;
                var prev = merged[existingIdx];
                merged[existingIdx] = (prev.ProfileId, Math.Min(60000, prev.Count + entry.Count));
            }
            else if (merged.Count < 8)
            {
                indexById[chosenId] = merged.Count;
                merged.Add((chosenId, Math.Min(60000, entry.Count)));
            }
        }

        return merged;
    }
}
