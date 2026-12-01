using System;

namespace SprocketTacticalAI.Tests;

public static class ModBridgeTests
{
    public static int Run()
    {
        int passed = 0;

        void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!Equals(expected, actual))
                throw new InvalidOperationException($"ModBridgeTests failed [{label}]: expected '{expected}', got '{actual}'.");
            passed++;
        }

        void AssertTrue(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException($"ModBridgeTests failed [{label}]: expected true.");
            passed++;
        }

        // 1. Ammo classification tests
        AssertEqual(TacticalAmmoKind.Kinetic, BridgePolicies.ClassifyAmmo("apfsds_gen4", "", ""), "classify apfsds_gen4");
        AssertEqual(TacticalAmmoKind.ChemicalHeat, BridgePolicies.ClassifyAmmo("heat", "HEAT", "HEAT-FS"), "classify heat");
        AssertEqual(TacticalAmmoKind.HighExplosive, BridgePolicies.ClassifyAmmo("he", "HE", "High Explosive"), "classify he");
        AssertEqual(TacticalAmmoKind.HighExplosive, BridgePolicies.ClassifyAmmo("hesh", "HESH", "HESH"), "classify hesh");
        AssertEqual(TacticalAmmoKind.Atgm, BridgePolicies.ClassifyAmmo("atgm_tandem", "", ""), "classify atgm_tandem");
        AssertEqual(TacticalAmmoKind.Kinetic, BridgePolicies.ClassifyAmmo("vanilla", "STOCK", "Vanilla ammunition"), "classify vanilla");
        AssertEqual(TacticalAmmoKind.Kinetic, BridgePolicies.ClassifyAmmo("aphe", "APHE", "APHE"), "classify aphe stays kinetic");
        AssertEqual(TacticalAmmoKind.ChemicalHeat, BridgePolicies.ClassifyAmmo("tandem_warhead", "HEAT", "Tandem HEAT"), "classify tandem_warhead");
        AssertEqual(TacticalAmmoKind.Atgm, BridgePolicies.ClassifyAmmo("kobra", "GLATGM", "9M112 Kobra"), "classify glatgm");
        AssertEqual(TacticalAmmoKind.Unknown, BridgePolicies.ClassifyAmmo("custom_round", "?", "Experimental"), "classify unknown");

        // 2. Smart ammo selection tests
        var mixed = new[]
        {
            ("apfsds_gen4", "APFSDS", "APFSDS Gen 4", 12),
            ("heat", "HEAT", "HEAT-FS", 6),
            ("he", "HE", "HE-Frag", 4),
            ("atgm_tandem", "ATGM", "Tandem ATGM", 0)
        };

        // No-op when already selected and stocked
        AssertEqual<string?>(null, BridgePolicies.SelectNextAmmo(mixed, "apfsds_gen4", TacticalAmmoKind.Kinetic), "no-op when kinetic already selected");
        AssertEqual<string?>(null, BridgePolicies.SelectNextAmmo(mixed, "heat", TacticalAmmoKind.ChemicalHeat), "no-op when heat already selected");

        // Switch when different desired kind has stock
        AssertEqual<string?>("heat", BridgePolicies.SelectNextAmmo(mixed, "apfsds_gen4", TacticalAmmoKind.ChemicalHeat), "switch kinetic -> heat");
        AssertEqual<string?>("he", BridgePolicies.SelectNextAmmo(mixed, "apfsds_gen4", TacticalAmmoKind.HighExplosive), "switch kinetic -> he");

        // Desired kind has 0 rounds while current is stocked -> keep current (no pointless thrash)
        AssertEqual<string?>(null, BridgePolicies.SelectNextAmmo(mixed, "apfsds_gen4", TacticalAmmoKind.Atgm), "keep stocked current when desired is empty");

        // Empty-stock fallback when currentNextProfileId has 0 rounds -> fallback to stocked round
        AssertEqual<string?>("apfsds_gen4", BridgePolicies.SelectNextAmmo(mixed, "atgm_tandem", TacticalAmmoKind.Atgm), "empty current + empty desired falls back to kinetic");

        var depletedHeat = new[]
        {
            ("heat", "HEAT", "HEAT-FS", 0),
            ("he", "HE", "HE-Frag", 5),
            ("apfsds_gen4", "APFSDS", "APFSDS Gen 4", 8)
        };
        AssertEqual<string?>("apfsds_gen4", BridgePolicies.SelectNextAmmo(depletedHeat, "heat", TacticalAmmoKind.ChemicalHeat), "empty heat falls back to apfsds");

        var allEmpty = new[]
        {
            ("apfsds_gen4", "APFSDS", "APFSDS", 0),
            ("heat", "HEAT", "HEAT", 0)
        };
        AssertEqual<string?>(null, BridgePolicies.SelectNextAmmo(allEmpty, "apfsds_gen4", TacticalAmmoKind.Kinetic), "all empty returns null");

        // 3. Expedition Boss policy tests
        AssertEqual(ExpeditionBossKind.Fortress, BridgePolicies.ParseBossKind("Fortress"), "parse Fortress");
        AssertEqual(ExpeditionBossKind.Hunter, BridgePolicies.ParseBossKind("The Hunter"), "parse The Hunter");
        AssertEqual(ExpeditionBossKind.Battery, BridgePolicies.ParseBossKind("battery"), "parse battery");
        AssertEqual(ExpeditionBossKind.None, BridgePolicies.ParseBossKind(""), "parse empty");

        var fortress = BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.Fortress, isActiveBossUnit: true, isBossEscort: false);
        AssertTrue(fortress.DeferToExpeditionNative, "Fortress active boss defers");
        AssertTrue(fortress.HoldDugInPosition && !fortress.AllowAdvance && fortress.ForceStopToFire, "Fortress holds dug-in");

        var battery = BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.Battery, isActiveBossUnit: true, isBossEscort: false);
        AssertTrue(battery.DeferToExpeditionNative, "Battery active boss defers");
        AssertTrue(battery.KeepMaxRangeAndRetreat && !battery.AllowAdvance && battery.PreferredMinRangeM >= 500f, "Battery keeps max range and retreats");

        var hunter = BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.Hunter, isActiveBossUnit: true, isBossEscort: false);
        AssertTrue(hunter.DeferToExpeditionNative, "Hunter active boss defers");
        AssertTrue(hunter.HuntPlayerWithEscorts && hunter.AllowAdvance && !hunter.ForceStopToFire, "Hunter hunts player");

        var escort = BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.Hunter, isActiveBossUnit: false, isBossEscort: true);
        AssertTrue(!escort.DeferToExpeditionNative && escort.HuntPlayerWithEscorts, "Hunter escort does not defer but follows hunter guidance");

        // 4. Sandbox vs Combat Scenario gating tests
        AssertTrue(BridgePolicies.IsSandboxScene("Sandbox", ""), "detect Sandbox scene name");
        AssertTrue(BridgePolicies.IsSandboxScene("Sandbox (Low performance)", "Assets/Scenes/Game Scenes/Sandbox (Low performance).unity"), "detect Flat Sandbox scene");
        AssertTrue(!BridgePolicies.IsSandboxScene("Ambush", "Assets/Scenes/Game Scenes/Ambush.unity"), "Ambush is not Sandbox");
        AssertTrue(!BridgePolicies.IsCombatScenario(scenarioModeValue: 1, setupContextModeValue: 1, isExpeditionSession: false, hasDesignerCore: false, "Sandbox", ""), "SupportedGameModes.Sandbox rejected");
        AssertTrue(!BridgePolicies.IsCombatScenario(scenarioModeValue: 2, setupContextModeValue: 2, isExpeditionSession: false, hasDesignerCore: false, "Sandbox (Low performance)", ""), "Sandbox scene name rejected even if mode=2");
        AssertTrue(!BridgePolicies.IsCombatScenario(scenarioModeValue: 2, setupContextModeValue: 1, isExpeditionSession: false, hasDesignerCore: false, "Defence", ""), "SetupContext Sandbox on Defence rejected");
        AssertTrue(!BridgePolicies.IsCombatScenario(scenarioModeValue: 2, setupContextModeValue: 2, isExpeditionSession: true, hasDesignerCore: false, "Defence", ""), "Expedition session ScenarioGameMode rejected");
        AssertTrue(!BridgePolicies.IsCombatScenario(scenarioModeValue: 2, setupContextModeValue: 2, isExpeditionSession: false, hasDesignerCore: true, "Defence", ""), "DesignerCore present rejected");
        AssertTrue(BridgePolicies.IsCombatScenario(scenarioModeValue: 2, setupContextModeValue: 2, isExpeditionSession: false, hasDesignerCore: false, "Ambush", "Assets/Scenes/Game Scenes/Ambush.unity"), "Genuine Mission scenario accepted");

        // 5. Elevated observer floor guard (never lower observer below native cupola when scoped in at 0.14m!)
        AssertTrue(!BridgePolicies.ShouldSubstituteElevatedObserverY(nativeEyeY: 12.40f, candidateObserverY: 10.64f),
            "Scoped-in 0.14m camera sample below native cupola height must be rejected");
        AssertTrue(!BridgePolicies.ShouldSubstituteElevatedObserverY(nativeEyeY: 12.40f, candidateObserverY: 12.42f),
            "Negligible <= 5cm observer delta must be skipped");
        AssertTrue(BridgePolicies.ShouldSubstituteElevatedObserverY(nativeEyeY: 12.40f, candidateObserverY: 16.50f),
            "Genuine elevated third-person camera height above cupola is accepted");

        // 6. AI Blueprint Ammo Mix Clamping & Profile Sanitization (0.1.5)
        // Leopard 2a6-AMAP reproduction: 40 rounds carried (26 APFSDS + 14 HEAT) vs 33 bustle slots
        var leoMix = new[] { ("apfsds_gen3", 26), ("heat_fs", 14) };
        var leoClamped = BridgePolicies.ClampAmmoMixToCapacity(leoMix, 33);
        AssertEqual(2, leoClamped.Count, "Leopard 2a6-AMAP clamped mix preserves both shell types");
        AssertEqual(33, leoClamped[0].Count + leoClamped[1].Count, "Leopard 2a6-AMAP clamped mix sums to exact 33 slots");
        AssertEqual("apfsds_gen3", leoClamped[0].ProfileId, "Leopard 2a6-AMAP primary shell stays #1");
        AssertTrue(leoClamped[0].Count == 21 && leoClamped[1].Count == 12, "Leopard 2a6-AMAP proportional 21+12=33 split");

        // STRV-122A reproduction: 36 rounds carried (24 APFSDS + 12 HE) vs 33 bustle slots
        var strvMix = new[] { ("apfsds_gen4", 24), ("he_frag", 12) };
        var strvClamped = BridgePolicies.ClampAmmoMixToCapacity(strvMix, 33);
        AssertEqual(33, strvClamped[0].Count + strvClamped[1].Count, "STRV-122A clamped mix sums to exact 33 slots");
        AssertTrue(strvClamped[0].Count >= 21 && strvClamped[1].Count >= 10, "STRV-122A preserves 2:1 shell balance");

        // Small rack (2 slots) with 3 shell types keeps first 2 types at 1 round each
        var tinyClamped = BridgePolicies.ClampAmmoMixToCapacity(
            new[] { ("apfsds", 15), ("heat", 10), ("he", 5) }, 2);
        AssertEqual(2, tinyClamped.Count, "Tiny 2-slot rack keeps top 2 types");
        AssertEqual(1, tinyClamped[0].Count, "Tiny rack slot 1 has 1 round");
        AssertEqual(1, tinyClamped[1].Count, "Tiny rack slot 2 has 1 round");

        // Already fitting mix stays untouched
        var fittingMix = BridgePolicies.ClampAmmoMixToCapacity(new[] { ("apfsds", 20), ("heat", 10) }, 33);
        AssertEqual(30, fittingMix[0].Count + fittingMix[1].Count, "Under-capacity mix is not altered");
        AssertEqual(0, BridgePolicies.ClampAmmoMixToCapacity(leoMix, 0).Count, "Zero capacity returns empty");

        // Disallowed/missing shell replacement & deduplication
        var allowedSet = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        {
            "vanilla", "apds_late", "heat_early"
        };
        var catalog = new[]
        {
            ("apds_late", "apfsds", "APDS Late"),
            ("heat_early", "heat", "HEAT Early")
        };

        var validMix = BridgePolicies.SanitizeAmmoMixProfiles(
            new[] { ("apds_late", 20), ("heat_early", 10) },
            id => allowedSet.Contains(id),
            catalog,
            out bool validChanged);
        AssertTrue(!validChanged && validMix.Count == 2, "Valid era mix is unchanged");

        var eraBrokenMix = BridgePolicies.SanitizeAmmoMixProfiles(
            new[] { ("apfsds_future_1995", 18), ("deleted_he_shell", 8), ("vanilla", 4) },
            id => allowedSet.Contains(id),
            catalog,
            out bool brokenChanged);
        AssertTrue(brokenChanged, "Disallowed/deleted shells mark mix as changed");
        AssertEqual(2, eraBrokenMix.Count, "Replaced kinetic + merged vanilla yields 2 clean rows");
        AssertEqual("apds_late", eraBrokenMix[0].ProfileId, "Future APFSDS replaced with allowed era kinetic APDS");
        AssertEqual(18, eraBrokenMix[0].Count, "Kinetic count preserved");
        AssertEqual("vanilla", eraBrokenMix[1].ProfileId, "Deleted HE with no era HE match falls back to vanilla and merges");
        AssertEqual(12, eraBrokenMix[1].Count, "Merged vanilla count = 8 + 4 = 12");

        return passed;
    }
}
