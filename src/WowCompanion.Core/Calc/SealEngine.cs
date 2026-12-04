namespace WowCompanion.Core.Calc;

/// <summary>A paladin seal: the holy damage it adds to your melee, per hit and per second, and what it costs.</summary>
public sealed record SealDamage(string Name, string Rank, double PerProc, double PerSecond, string How, double Cost,
    int DurationMs, int GcdMs);

/// <summary>
/// Holy damage on your melee hits from a paladin seal, with your main hand, sheet and talents:
///   Seal of Command: a 70% weapon damage holy strike on a chance per swing, 7 a minute (the Classic rate; the client
///     data has no rate), priced by <see cref="DamageEngine"/> (melee crit and hit, talents);
///   seals that hit with a spell on every swing (Seal of Fury): that spell on each landed swing;
///   Seal of Righteousness (a scripted effect): the Classic formula, rank value x weapon speed (approximate).
/// Seals without damage on hit (the Crusader, Justice, Light, Wisdom) aren't listed.
/// </summary>
public static class SealEngine
{
    public const double CommandPpm = 7;

    public static List<SealDamage> Seals(CalcDataService data, int classId, int level, CharacterSheet sheet,
        IReadOnlyList<TalentSpell> talents, GearItem? mainHand, int levelDiff, IReadOnlyCollection<int>? knownIds)
    {
        var result = new List<SealDamage>();
        if (classId != 2 || mainHand is not { IsWeapon: true }) return result;
        var seals = data.GetCastSpells(classId, level).Where(s => s.Name.StartsWith("Seal of ", StringComparison.Ordinal)).ToList();
        var effects = data.GetEffects(seals.Select(s => s.Id).Concat(talents.Select(t => t.SpellId)).ToList());
        var swing = WeaponEngine.Swing(mainHand, sheet, false, false, false, levelDiff);
        var speed = mainHand.DelayMs / 1000.0;
        var landedPerSecond = (100 - swing.Miss) / 100 / speed;

        foreach (var group in seals.GroupBy(s => s.Name))
        {
            // Your rank (from your spellbook), else the highest you could have.
            var seal = group.FirstOrDefault(s => knownIds?.Contains(s.Id) == true) ?? group.First();
            if (knownIds is { Count: > 0 } && !group.Any(s => knownIds.Contains(s.Id))) continue;
            var own = effects.GetValueOrDefault(seal.Id) ?? [];
            var cost = seal.PowerCost + seal.PowerCostPct * sheet.BaseMana / 100;
            SealDamage? found = null;
            foreach (var e in own.Where(e => e.Effect == 6))
            {
                if (e.TriggerSpell > 0 && Priced(e.TriggerSpell) is { } hit)
                {
                    if (e.Aura == 42)
                        found = new SealDamage(seal.Name, seal.Rank, hit, hit * CommandPpm / 60,
                            $"{CommandPpm:0} procs a minute (assumed)", cost, seal.DurationMs, seal.GcdMs);
                    else
                        found = new SealDamage(seal.Name, seal.Rank, hit, hit * landedPerSecond, "every landed swing", cost,
                            seal.DurationMs, seal.GcdMs);
                    break;
                }
                if (e.Aura == 4 && e.TriggerSpell == 0 && e.Index == 0 && seal.Name == "Seal of Righteousness" && e.BasePoints > 100)
                {
                    // Classic: two-hand 1.2 x 1.03 x speed x value / 100, one-hand 85% of that; spell power scaled with
                    // weapon speed (about 9% at a 3.5 speed two-hander).
                    var twoHand = mainHand.InventoryType == 17;
                    var basic = 1.2 * 1.03 * speed * e.BasePoints / 100 * (twoHand ? 1 : 0.85);
                    var power = sheet.SpellPowerFor(1) * 0.092 * speed / (twoHand ? 3.5 : 2.5) * (twoHand ? 1 : 0.85);
                    var each = (basic + power) * (1 + sheet.DamagePctFor(1) / 100);
                    found = new SealDamage(seal.Name, seal.Rank, each, each * landedPerSecond, "every landed swing (approximate)", cost,
                        seal.DurationMs, seal.GcdMs);
                    break;
                }
            }
            if (found is not null && found.PerSecond > 0) result.Add(found);
        }
        return result.OrderByDescending(s => s.PerSecond).ToList();

        // A triggered damage spell, priced with your sheet, talents and weapon (crit and chance to land in).
        double? Priced(int spellId)
        {
            var spell = data.GetCalcSpellsFor([spellId], []).FirstOrDefault(s => s.Id == spellId);
            if (spell is null || !spell.Damages) return null;
            var all = data.GetEffects(new[] { spellId }.Concat(talents.Select(t => t.SpellId)).ToList());
            var r = DamageEngine.Compute(spell, all, sheet, talents, levelDiff, mainHand, null);
            return r.ExpectedPerCast > 0 ? r.ExpectedPerCast : null;
        }
    }
}
