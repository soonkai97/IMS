using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ims.Architecture.Tests;

/// <summary>
/// The sign-in fails closed (DDD-24, security review). <c>LoginHandler</c> turns a <c>LoginDecision</c> into an outcome with a <c>switch</c>. If that switch only listed the refusals, a new value of the enum
/// that nobody handled would fall out of the switch and be read as "the password was accepted": a person signed in without a decision. So every switch over the decision names EVERY value,
/// <c>PasswordAccepted</c> included, and ends in a <c>default</c> that throws. A detector over fixture code proves the rule is not vacuous.
/// </summary>
public class SignInFailsClosedTests
{
    private const string EnumName = "LoginDecision";

    [Fact]
    public void EverySwitchOverTheLoginDecision_NamesEveryValueAndThrowsOnAnythingElse()
    {
        var sites = SourceFiles.In("Ims.Application")
            .SelectMany(f => DecisionSwitches.In(f.Root).Select(s => (File: f, Switch: s)))
            .ToList();

        Assert.NotEmpty(sites);   // the rule looks at something: LoginHandler decides the sign-in with such a switch

        Verify.NoOffenders(sites.SelectMany(s => s.Switch.Problems(ValueNames).Select(p => $"{s.File.Line(s.Switch.Node)}: {p}")),
            "A switch over the login decision must name every value and end in a default that throws, so a new value can never read as a sign-in (SignInFailsClosed):");
    }

    [Fact]
    public void TheEnumWalk_EveryDecisionIsHandledByTheLoginHandler()
    {
        var handler = SourceFiles.In("Ims.Application").Single(f => f.RelativePath.EndsWith("/LoginHandler.cs", StringComparison.Ordinal));
        var switches = DecisionSwitches.In(handler.Root).ToList();

        var site = Assert.Single(switches);
        Assert.Equal(ValueNames.OrderBy(n => n), site.Named.OrderBy(n => n));
    }

    private static string[] ValueNames => Enum.GetNames(typeof(Ims.Domain.LoginDecision));

    // ---- The detector, over fixture code ----

    [Theory]
    [InlineData("class C { int M(D d) { switch (d) { case LoginDecision.A: return 1; case LoginDecision.B: return 2; default: throw new System.InvalidOperationException(); } } }")]
    [InlineData("class C { int M(D d) { switch (d) { case LoginDecision.A or LoginDecision.B: return 1; default: throw new System.InvalidOperationException(); } } }")]
    [InlineData("class C { int M(D d) => d switch { LoginDecision.A => 1, LoginDecision.B => 2, _ => throw new System.InvalidOperationException() }; }")]
    public void TheDetector_AcceptsASwitchThatNamesEveryValueAndThrows(string code)
    {
        var site = Assert.Single(DecisionSwitches.In(CSharpSyntaxTree.ParseText(code).GetRoot()));

        Assert.Empty(site.Problems(["A", "B"]));
    }

    [Theory]
    [InlineData("class C { void M(D d) { switch (d) { case LoginDecision.A: break; default: throw new System.InvalidOperationException(); } } }", "B")]
    [InlineData("class C { void M(D d) { switch (d) { case LoginDecision.A: break; case LoginDecision.B: break; } } }", "default")]
    [InlineData("class C { void M(D d) { switch (d) { case LoginDecision.A: break; case LoginDecision.B: break; default: break; } } }", "default")]
    [InlineData("class C { int M(D d) => d switch { LoginDecision.A => 1, LoginDecision.B => 2, _ => 0 }; }", "default")]
    [InlineData("class C { int M(D d) => d switch { LoginDecision.A => 1, _ => throw new System.InvalidOperationException() }; }", "B")]
    public void TheDetector_FlagsAMissingValueOrAMissingThrow(string code, string problem)
    {
        var site = Assert.Single(DecisionSwitches.In(CSharpSyntaxTree.ParseText(code).GetRoot()));

        Assert.Contains(site.Problems(["A", "B"]), p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("class C { void M(int x) { switch (x) { case 1: break; default: break; } } }")]
    [InlineData("class C { void M(D d) { var s = d.ToString(); if (d == Other.A) { } } }")]
    public void TheDetector_IgnoresEverythingElse(string code)
    {
        Assert.Empty(DecisionSwitches.In(CSharpSyntaxTree.ParseText(code).GetRoot()));
    }

    private sealed record Site(SyntaxNode Node, HashSet<string> Named, bool ThrowsByDefault)
    {
        public IEnumerable<string> Problems(IEnumerable<string> values)
        {
            foreach (var v in values.Where(v => !Named.Contains(v))) yield return $"does not name {EnumName}.{v}";
            if (!ThrowsByDefault) yield return "has no default that throws";
        }
    }

    private static class DecisionSwitches
    {
        public static IEnumerable<Site> In(SyntaxNode root)
        {
            foreach (var s in root.DescendantNodes().OfType<SwitchStatementSyntax>())
            {
                var labels = s.Sections.SelectMany(x => x.Labels).ToList();
                var named = NamesIn(labels.Where(l => l is not DefaultSwitchLabelSyntax));
                if (named.Count == 0) continue;
                var defaults = s.Sections.Where(x => x.Labels.Any(l => l is DefaultSwitchLabelSyntax)).ToList();
                yield return new Site(s, named, defaults.Count == 1 && defaults[0].Statements.OfType<ThrowStatementSyntax>().Any());
            }

            foreach (var s in root.DescendantNodes().OfType<SwitchExpressionSyntax>())
            {
                var named = NamesIn(s.Arms.Where(a => a.Pattern is not DiscardPatternSyntax).Select(a => (SyntaxNode)a.Pattern));
                if (named.Count == 0) continue;
                var discard = s.Arms.Where(a => a.Pattern is DiscardPatternSyntax).ToList();
                yield return new Site(s, named, discard.Count == 1 && discard[0].Expression is ThrowExpressionSyntax);
            }
        }

        private static HashSet<string> NamesIn(IEnumerable<SyntaxNode> nodes) =>
            nodes.SelectMany(n => n.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>())
                .Where(m => m.Expression is IdentifierNameSyntax { Identifier.Text: EnumName } or MemberAccessExpressionSyntax { Name.Identifier.Text: EnumName })
                .Select(m => m.Name.Identifier.Text)
                .ToHashSet();
    }
}
