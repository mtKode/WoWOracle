namespace WowCompanion.Core.Calc;

/// <summary>
/// A spell in the rotation: what one cast does (expected, crits and misses in) and how it fits in time.
/// </summary>
public sealed record SimSpell(string Name, string Source, double Amount, double CastMs, double BusyMs, double CooldownMs,
    double SpreadMs, double Cost)
{
    /// <summary>Spells pressed with the same button share its cooldown (a seal's judgements: one seal at a time).</summary>
    public string Group { get; init; } = Name;
    /// <summary>Castable only while this seal is on (a seal's judgement).</summary>
    public string? Requires { get; init; }
    /// <summary>Seals share one slot: casting one replaces the other.</summary>
    public const string SealGroup = "Seal";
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
        string? seal = null;
        while (t < seconds - Epsilon && guard++ < 100_000)
        {
            SimSpell? pick = null;
            var waitingOnMana = false;
            foreach (var s in order)
            {
                if (ready[s.Group] > t + Epsilon) continue;
                if (s.Requires is not null && s.Requires != seal) continue;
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
            if (pick.Group == SimSpell.SealGroup) seal = pick.Name;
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
        IReadOnlySet<string> turnedOn, IReadOnlyCollection<int>? knownIds = null)
    {
        // Your spellbook: per name the ranks you know.
        var known = knownIds is { Count: > 0 } ? data.SpellRanks(knownIds) : null;
        var spells = new List<SimSpell>();
        var skipped = new List<SimSkipped>();
        var all = data.GetCalcSpells(classId, level).Where(s => healing ? s.Heals : s.Damages).ToList();
        var pressed = data.GetCastSpells(classId, level);
        var pressedIds = pressed.Select(p => p.Id).ToHashSet();
        var effects = data.GetEffects(all.Select(s => s.Id).Concat(talents.Select(t => t.SpellId)).ToList());
        // Paladin seals: cast (every 30 s) for their holy damage on your hits; a judgement needs its seal on.
        var seals = healing ? [] : SealEngine.Seals(data, classId, level, sheet, talents, mainHand, levelDiff, knownIds);
        foreach (var s in seals)
        {
            if (turnedOff.Contains(s.Name))
            {
                skipped.Add(new SimSkipped(s.Name, "turned off", true));
                continue;
            }
            var lasts = s.DurationMs > 0 ? s.DurationMs : 30000;
            spells.Add(new SimSpell(s.Name, $"{(s.Rank.Length > 0 ? s.Rank + ", " : "")}{Math.Round(s.PerProc):0} holy a hit, {s.How}",
                s.PerSecond * lasts / 1000, 0, s.GcdMs > 0 ? s.GcdMs : 1500, lasts, lasts, s.Cost)
            {
                Group = SimSpell.SealGroup,
            });
        }

        foreach (var group in all.GroupBy(s => s.Name))
        {
            var name = group.Key;
            // In your spellbook: the spell, or for a seal's judgement the seal (its rank is the judgement's).
            var bookName = name.StartsWith("Judgement of ", StringComparison.Ordinal) ? "Seal of " + name["Judgement of ".Length..] : name;
            var bookRanks = known?.GetValueOrDefault(bookName);
            if (name.StartsWith("Seal of ", StringComparison.Ordinal))
            {
                // Seals with damage on hit are above; the rest need a main-hand weapon or don't hit.
                if (healing || seals.Any(s => s.Name == name)) continue;
                skipped.Add(new SimSkipped(name, mainHand is null ? "a seal: needs a main-hand weapon for its damage on hit" : "a seal without damage on hit", false));
                continue;
            }

            SimSpell? best = null;
            var bestExact = 0;
            var bestDescription = "";
            foreach (var spell in group)
            {
                // The spell you press for this one: itself, the same name and rank, or Judgement for a seal's judgement.
                var press = pressedIds.Contains(spell.Id) ? pressed.First(p => p.Id == spell.Id)
                    : name.StartsWith("Judgement of ", StringComparison.Ordinal)
                        ? pressed.FirstOrDefault(p => p.Name == "Judgement")
                        : pressed.FirstOrDefault(p => p.Name == name && p.Rank == spell.Rank)
                          ?? (spell.Rank.Length == 0 ? pressed.FirstOrDefault(p => p.Name == name) : null);
                if (press is null || press.DurationMs < 0) continue; // a lasting buff (Righteous Fury), not a cast
                // Only the ranks you know (a rune or book version of the same name is another spell).
                if (bookRanks is not null && !bookRanks.Contains(spell.Rank) && !knownIds!.Contains(spell.Id) && !knownIds.Contains(press.Id)
                    && !(spell.Rank.Length == 0 && bookRanks.Contains(""))) continue;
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
                var candidate = new SimSpell(name, source, amount * ticks, castMs, busyMs, Cooldown(press), spreadMs, cost)
                {
                    Group = press.Name,
                    // A seal's judgement goes off only while that seal is on (when the sim casts seals).
                    Requires = name.StartsWith("Judgement of ", StringComparison.Ordinal) && seals.Any(s => s.Name == bookName) ? bookName : null,
                };
                // Your very spell (its id, or the one you press at that rank, is in your spellbook) beats a same-rank
                // version from the game data (a rune's Exorcism hits any target; yours only Undead and Demons).
                // 2: the spell itself is in your spellbook; 1: the one you press at that rank (a damage or heal part).
                var exact = knownIds is null ? 0 : knownIds.Contains(spell.Id) ? 2 : knownIds.Contains(press.Id) && press.Rank == spell.Rank ? 1 : 0;
                if (best is null || exact > bestExact || (exact == bestExact && candidate.Amount > best.Amount))
                {
                    best = candidate;
                    bestExact = exact;
                    bestDescription = spell.Description.Length > 0 ? spell.Description : press.Description;
                }
            }
            if (best is null)
            {
                skipped.Add(new SimSkipped(name, "nothing you press casts it (a proc, a part of another spell, or a lasting buff)", false));
                continue;
            }

            var description = bestDescription;
            var condition = description.Contains("20% or less health", StringComparison.OrdinalIgnoreCase) ? "only below 20% health"
                : description.Contains("Undead or Demon", StringComparison.OrdinalIgnoreCase)
                  || description.Contains("Undead and Demon", StringComparison.OrdinalIgnoreCase) ? "only on Undead and Demons"
                : null;
            if (known is not null && bookRanks is null && !turnedOn.Contains(name))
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

        // The cooldown after talents and set bonuses that shorten it (spell modifier 11: Improved Judgement).
        double Cooldown(CalcDataService.CastSpell press)
        {
            double flat = 0, pct = 0;
            foreach (var talent in talents)
                foreach (var e in effects.GetValueOrDefault(talent.SpellId) ?? [])
                {
                    if (e.Effect != 6 || e.Aura is not (107 or 108) || e.Misc0 != 11 || !Overlaps(e.Mask, press.Mask)) continue;
                    if (e.Aura == 107) flat += talent.Amount(e);
                    else pct += talent.Amount(e);
                }
            return Math.Max(0, (press.CooldownMs + flat) * (1 + pct / 100));
        }
    }

    private static bool Overlaps(int[] a, int[] b)
    {
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if ((a[i] & b[i]) != 0) return true;
        return false;
    }
}
