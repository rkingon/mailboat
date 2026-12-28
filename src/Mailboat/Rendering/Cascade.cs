using AngleSharp.Css;
using AngleSharp.Dom;
using Mailboat.Css;

namespace Mailboat.Rendering;

/// <summary>A declaration that won, with where its value came from.</summary>
/// <param name="Rank">How strong it is among everything said of its element; the cascade's own order.</param>
/// <param name="VariableOrder">Where the media query's last variable in it was set, which settles two of one rank.</param>
internal sealed record Won(string Property, string Value, Condition From, string Written, int Rank, int VariableOrder);

/// <summary>The CSS cascade for one element: which declarations win under a condition, in the order that keeps them won.</summary>
internal sealed class Cascade(IReadOnlyList<Stylesheet> sheets, Values values)
{
    private readonly record struct Claim(bool Important, bool OwnStyle, bool Project, Priority Specificity, int Order, Condition From, CssDeclaration Declaration);

    /// <summary>Everything that says anything of an element, weakest first.</summary>
    internal sealed class Claims
    {
        private readonly List<Claim> _claims;
        private readonly Values _values;

        private Claims(List<Claim> claims, Values values) => (_claims, _values) = (claims, values);

        internal static Claims Of(IElement element, IReadOnlyList<Stylesheet> sheets, Values values)
        {
            var claims = new List<Claim>();
            var order = 0;
            for (var s = 0; s < sheets.Count; s++)
            {
                foreach (var rule in sheets[s].Rules)
                {
                    if (rule.Selector.Match(element, null))
                    {
                        claims.AddRange(rule.Declarations.Select(d => new Claim(d.Important, false, s > 0, rule.Specificity, order++, rule.Condition, d)));
                    }
                }
            }
            if (element.GetAttribute("style") is { Length: > 0 } style)
            {
                var own = CssSheet.Parse($"x{{{style}}}");
                if (own.Problems is [var problem, ..] || own.Nodes is not [{ Children.Count: 0 }])
                {
                    throw new EmailRenderException($"A style=\"{style}\" isn't CSS declarations{(own.Problems is [var p, ..] ? $": {p.Message}" : "")}. Fix: style=\"property: value; property: value\".");
                }
                claims.AddRange(own.Nodes[0].Declarations.Select(d => new Claim(d.Important, true, true, default, order++, Condition.Always, d)));
            }
            claims.Sort((a, b) =>
            {
                var by = a.Important.CompareTo(b.Important);
                by = by != 0 ? by : a.OwnStyle.CompareTo(b.OwnStyle);
                by = by != 0 ? by : a.Project.CompareTo(b.Project);
                by = by != 0 ? by : a.Specificity.CompareTo(b.Specificity);
                return by != 0 ? by : a.Order.CompareTo(b.Order);
            });
            return new(claims, values);
        }

        /// <summary>What wins under <paramref name="condition"/>: each property once, a longhand after the shorthand it refines.</summary>
        public List<Won> Under(Condition condition)
        {
            var won = new List<Won>();
            for (var rank = 0; rank < _claims.Count; rank++)
            {
                var claim = _claims[rank];
                if (condition.Implies(claim.From))
                {
                    won.RemoveAll(w => w.Property == claim.Declaration.Property || Covers(claim.Declaration.Property, w.Property));
                    var value = _values.Resolve(claim.Declaration.Value, condition.Media, out var variableOrder);
                    won.Add(new(claim.Declaration.Property, value, claim.From, claim.Declaration.Value, rank, variableOrder));
                }
            }
            return won;
        }

        /// <summary>
        /// What <paramref name="condition"/> changes: what its own rules won, a value it equals always included, so it undoes
        /// what an earlier condition changed; what a variable it sets changes; and a longhand either would otherwise take over.
        /// </summary>
        public List<Won> ChangedUnder(Condition condition)
        {
            if (condition is { Media: not null, State: not null })
            {
                return Together(condition);
            }
            var changed = new List<Won>();
            foreach (var won in Under(condition))
            {
                if ((won.From == condition && condition != Condition.Always)
                    || won.Value != _values.Resolve(won.Written, null)
                    || changed.Exists(c => Covers(c.Property, won.Property)))
                {
                    changed.Add(won);
                }
            }
            return changed;
        }

        /// <summary>What a state in a media query looks like, where the state's class over the media query's doesn't already show it.</summary>
        private List<Won> Together(Condition condition)
        {
            var changed = new List<Won>();
            if (!_claims.Exists(c => c.From.State == condition.State && condition.Implies(c.From)))
            {
                return changed;
            }
            var state = ChangedUnder(new(null, condition.State));
            var media = Under(new(condition.Media, null));
            foreach (var won in Under(condition))
            {
                var shown = state.Find(w => w.Property == won.Property) ?? media.Find(w => w.Property == won.Property);
                if (won.Value != shown?.Value || state.Exists(c => Covers(c.Property, won.Property)) || changed.Exists(c => Covers(c.Property, won.Property)))
                {
                    changed.Add(won);
                }
            }
            return changed;
        }
    }

    /// <summary>
    /// What each condition changes, each with the layer of blocks it goes in: where two conditions that hold at once set one
    /// property, the stronger is written after the weaker, however their media queries were ordered first.
    /// </summary>
    internal static ILookup<Condition, (int Layer, Won Won)> Layered(IReadOnlyList<(Condition Condition, List<Won> Changed)> conditions)
    {
        var placed = new List<(int Layer, int Index, Won Won)>();
        foreach (var (index, won) in conditions.SelectMany((c, i) => c.Changed.Select(w => (Index: i, Won: w))).OrderBy(c => c.Won.Rank).ThenBy(c => c.Won.VariableOrder))
        {
            var layer = 0;
            foreach (var before in placed)
            {
                if (Kind(before.Index) == Kind(index) && (before.Won.Property == won.Property || Covers(before.Won.Property, won.Property) || Covers(won.Property, before.Won.Property)))
                {
                    layer = Math.Max(layer, before.Index > index ? before.Layer + 1 : before.Layer);
                }
            }
            placed.Add((layer, index, won));
        }
        return placed.ToLookup(p => conditions[p.Index].Condition, p => (p.Layer, p.Won));

        (bool, bool) Kind(int index) => (conditions[index].Condition.Media is null, conditions[index].Condition.State is null);
    }

    public Claims Of(IElement element) => Claims.Of(element, sheets, values);

    /// <summary>Whether setting <paramref name="shorthand"/> sets <paramref name="property"/> too.</summary>
    internal static bool Covers(string shorthand, string property) => shorthand switch
    {
        "border" => property.StartsWith("border-", StringComparison.Ordinal) && !property.EndsWith("radius", StringComparison.Ordinal)
            && property is not ("border-collapse" or "border-spacing"),
        "border-width" or "border-style" or "border-color" => property.StartsWith("border-", StringComparison.Ordinal)
            && property.EndsWith(shorthand["border".Length..], StringComparison.Ordinal) && property != shorthand,
        "border-radius" => property.EndsWith("-radius", StringComparison.Ordinal),
        "font" => property is "line-height" || property.StartsWith("font-", StringComparison.Ordinal),
        "background" or "margin" or "padding" or "list-style" or "text-decoration" or "outline" or "border-top" or "border-right" or "border-bottom" or "border-left" =>
            property.StartsWith(shorthand + "-", StringComparison.Ordinal),
        _ => false,
    };
}
