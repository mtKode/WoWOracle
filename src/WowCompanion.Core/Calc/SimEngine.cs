namespace WowCompanion.Core.Calc;

/// <summary>
/// A spell in the rotation: what one cast does (expected, crits and misses in) and how it fits in time.
/// </summary>
public sealed record SimSpell(string Name, string Source, double Amount, double CastMs, double BusyMs, double CooldownMs,
    double SpreadMs, double Cost)
{
    /// <summary>Spells pressed with the same button share its cooldown (a seal's judgements: one seal at a time).</summary>
    public string Group { get; init; } = Name;
    /// <summary>What it does per second it keeps you busy: the order the rotation picks spells in.</summary>
    public double PerBusySecond => Amount / Math.Max(0.5, BusyMs / 1000);
}

/// <summary>A spell the rotation leaves out, and why.</summary>
public sealed record SimSkipped(string Name, string Reason, bool ByChoice);

/// <summary>One spell's part in a run.</summary>
public sealed record SimSpellTotal(string Name, int Casts, double Amount);

/// <summary>A run of the rotation over a set time.</summary>
public sealed record SimRun(double Seconds, double Total, double White, double ManaUsed, double? OutOfManaAt,
    IReadOnlyList<SimSpellTotal> BySpell, IReadOnlyList<(double T, string Name)> Casts)
{
    public double PerSecond => Seconds > 0 ? Total / Seconds : 0;
}

/// <summary>
/// Potential damage (or healing) over a set time, from the game's spell data: every spell at your best rank, priced
/// by <see cref="DamageEngine"/> with your gear, talents and buffs, cast as often as its cast time, cooldown and the
/// global cooldown allow. Each moment it casts the ready spell that does the most per second it keeps you busy
/// (greedy: close to the best order, not a perfect one), with your white hits running alongside. Mana: you start full
/// and get mana per 5 back; with the mana limit off, every cast is affordable. No travel, movement, procs or target
/// health: what the character could do, to compare gear, talents and specs, not what a real fight gives.
/// </summary>
public static class SimEngine
{
    private const double Epsilon = 1e-6;

    public static SimRun Run(IReadOnlyList<SimSpell> spells, double whitePerSecond, double seconds, double mana, double mp5,
        bool limitMana)
    {
        var order = spells.OrderByDescending(s => s.PerBusySecond).ToList();
        var ready = spells.Select(s => s.Group).Distinct().ToDictionary(g => g, _ => 0.0);
        var totals = spells.ToDictionary(s => s.Name, _ => (Casts: 0, Amount: 0.0));
        var casts = new List<(double, string)>();
        double t = 0, used = 0;
        double? oom = null;
        var regen = mp5 / 5;
        var guard = 0;
        while (t < seconds - Epsilon && guard++ < 100_000)
        {
            SimSpell? pick = null;
            var waitingOnMana = false;
            foreach (var s in order)
            {
                if (ready[s.Group] > t + Epsilon) continue;
                if (t + s.CastMs / 1000 > seconds + Epsilon) continue; // wouldn't land in time
                if (limitMana && s.Cost > mana + Epsilon) { waitingOnMana = true; continue; }
                pick = s;
                break;
            }
            if (pick is null)
            {
                if (waitingOnMana && oom is null) oom = t;
                var next = ready.Values.Where(r => r > t + Epsilon).DefaultIfEmpty(seconds).Min();
                if (waitingOnMana) next = Math.Min(next, t + 1); // mana comes back while you wait
                var step = Math.Min(next, seconds) - t;
                if (step <= Epsilon) break;
                mana += regen * step;
                t += step;
                continue;
            }

            var lands = t + pick.CastMs / 1000;
            // A damage (or heal) over time counts only the part that lands before the time is up.
            var share = pick.SpreadMs > 0 ? Math.Clamp((seconds - lands) / (pick.SpreadMs / 1000), 0, 1) : 1;
            var have = totals[pick.Name];
            totals[pick.Name] = (have.Casts + 1, have.Amount + pick.Amount * share);
            casts.Add((t, pick.Name));
            mana -= pick.Cost;
            used += pick.Cost;
            if (mana < -Epsilon && oom is null) oom = t; // with the limit off: when you'd have run out
            // You can't stack your own damage over time: it's ready again when it ends (or its cooldown, if longer).
            ready[pick.Group] = t + Math.Max(pick.CooldownMs, pick.SpreadMs) / 1000;
            var busy = Math.Max(pick.BusyMs, pick.CastMs) / 1000;
            if (busy <= Epsilon)
                continue; // off the global cooldown (Judgement): the next spell goes at the same moment
            busy = Math.Min(busy, seconds - t);
            mana += regen * busy;
            t += busy;
        }

        var white = whitePerSecond * seconds;
        var bySpell = totals.Where(x => x.Value.Casts > 0)
            .Select(x => new SimSpellTotal(x.Key, x.Value.Casts, x.Value.Amount)).ToList();
        if (white > 0) bySpell.Add(new SimSpellTotal("White hits", 0, white));
        return new SimRun(seconds, bySpell.Sum(s => s.Amount), white, used, oom,
            bySpell.OrderByDescending(s => s.Amount).ToList(), casts);
    }

    /// <summary>
    /// The rotation's spells for a character: per spell name the best rank you could cast, priced by the calculator,
    /// with the cost, cooldown and cast time of the spell you press. Left out (with why): seals (their damage is a
    /// proc on your hits; the judgement counts), parts nothing presses, spells that need a low-health, Undead or
    /// Demon target (unless picked), spells not in your spellbook (when <paramref name="known"/> is given: the game data
    /// holds spells WoW Forever doesn't use; a seal's judgement needs the seal), and those turned off. For damage, a
    /// spell you cast on a friend (Light's Vigil) is left out: its damage comes when another spell hits.
    /// </summary>
    public static (List<SimSpell> Spells, List<SimSkipped> Skipped) Build(
        CalcDataService data, int classId, int level, CharacterSheet sheet, IReadOnlyList<TalentSpell> talents,
        int levelDiff, GearItem? mainHand, GearItem? ranged, bool healing, IReadOnlySet<string> turnedOff,
        IReadOnlySet<string> turnedOn, IReadOnlySet<string>? known = null)
    {
        var spells = new List<SimSpell>();
        var skipped = new List<SimSkipped>();
        var all = data.GetCalcSpells(classId, level).Where(s => healing ? s.Heals : s.Damages).ToList();
        var pressed = data.GetCastSpells(classId, level);
        var pressedIds = pressed.Select(p => p.Id).ToHashSet();
        var effects = data.GetEffects(all.Select(s => s.Id).Concat(talents.Select(t => t.SpellId)).ToList());

        foreach (var group in all.GroupBy(s => s.Name))
        {
            var name = group.Key;
            if (name.StartsWith("Seal of ", StringComparison.Ordinal))
            {
                skipped.Add(new SimSkipped(name, "a seal: its damage comes with your hits (not counted yet); its judgement is a spell of its own", false));
                continue;
            }

            SimSpell? best = null;
            foreach (var spell in group)
            {
                // The spell you press for this one: itself, the same name and rank, or Judgement for a seal's judgement.
                var press = pressedIds.Contains(spell.Id) ? pressed.First(p => p.Id == spell.Id)
                    : name.StartsWith("Judgement of ", StringComparison.Ordinal)
                        ? pressed.FirstOrDefault(p => p.Name == "Judgement")
                        : pressed.FirstOrDefault(p => p.Name == name && p.Rank == spell.Rank)
                          ?? (spell.Rank.Length == 0 ? pressed.FirstOrDefault(p => p.Name == name) : null);
                if (press is null || press.DurationMs < 0) continue; // a lasting buff (Righteous Fury), not a cast
                if (!healing && press.Description.Contains("friendly target", StringComparison.OrdinalIgnoreCase)
                    && !press.Description.Contains("enemy", StringComparison.OrdinalIgnoreCase)) continue; // cast on a friend
                var r = DamageEngine.Compute(spell, effects, sheet, talents, healing ? 0 : levelDiff, mainHand, ranged);
                var amount = healing ? r.HealPerCast : r.ExpectedPerCast;
                if (amount < 5) continue; // placeholders ("heals for 1")
                var own = press.Id == spell.Id;
                // An area on the ground hitting with this spell every second (Consecration) counts each hit.
                var ticks = own ? 1 : data.Ticks(press.Id);
                var cost = r.Cost > 0 ? r.Cost : press.PowerCost + press.PowerCostPct * sheet.BaseMana / 100;
                var castMs = own ? r.CastTimeMs : press.CastMs;
                var busyMs = own ? r.BusyMs : Math.Max(press.CastMs, press.GcdMs);
                var spreadMs = ticks > 1 ? press.DurationMs : r.SpreadMs;
                var source = (spell.Rank.Length > 0 ? spell.Rank : spell.Name) + (ticks > 1 ? $", {ticks} hits a cast" : "")
                             + (press.Name != name ? $", cast with {press.Name}" : "");
                var candidate = new SimSpell(name, source, amount * ticks, castMs, busyMs, press.CooldownMs, spreadMs, cost)
                {
                    Group = press.Name,
                };
                if (best is null || candidate.Amount > best.Amount) best = candidate;
            }
            if (best is null)
            {
                skipped.Add(new SimSkipped(name, "nothing you press casts it (a proc, a part of another spell, or a lasting buff)", false));
                continue;
            }

            var description = group.First().Description;
            var condition = description.Contains("20% or less health", StringComparison.OrdinalIgnoreCase) ? "only below 20% health"
                : description.Contains("Undead or Demon", StringComparison.OrdinalIgnoreCase)
                  || description.Contains("Undead and Demon", StringComparison.OrdinalIgnoreCase) ? "only on Undead and Demons"
                : null;
            // In your spellbook: the spell, or for a seal's judgement the seal.
            var bookName = name.StartsWith("Judgement of ", StringComparison.Ordinal) ? "Seal of " + name["Judgement of ".Length..] : name;
            if (known is not null && !known.Contains(bookName) && !turnedOn.Contains(name))
            {
                skipped.Add(new SimSkipped(name, bookName == name ? "not in your spellbook" : $"{bookName} isn't in your spellbook", true));
                continue;
            }
            if (turnedOff.Contains(name) || (condition is not null && !turnedOn.Contains(name)))
            {
                skipped.Add(new SimSkipped(name, turnedOff.Contains(name) ? "turned off" : condition!, true));
                continue;
            }
            spells.Add(best);
        }
        return (spells, skipped);
    }
}
