using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ims.Architecture.Tests;

/// <summary>
/// A business audit row comes from a domain event that a subscriber turns into <c>audit.Record(...)</c> (ddd-roadmap section 2.4, 2.5, 5), not from a call in a handler or an Application service. This is a ratchet:
/// the number of <c>audit.Record(</c> calls in <c>Features/*/UseCases</c> and <c>Features/*/Services</c> is committed and may only go down, one slice at a time. It was 43 after DDD-11b (the 51 calls of the
/// roadmap minus the eight sales-order handler calls that <c>SalesOrderAuditSubscriber</c> took over), 42 after DDD-14 (the one call of <c>SwitchModuleHandler</c>, taken over by <c>ModuleSwitchAuditSubscriber</c>), 34 after DDD-12 (the eight purchase-order handler calls, taken over by <c>PurchaseOrderAuditSubscriber</c>), 30 after DDD-13 (the four price-list handler calls, taken over by
/// <c>PriceListAuditSubscriber</c>), 24 after DDD-15 (the six role and user handler calls, taken over by <c>RoleAuditSubscriber</c> and <c>UserAuditSubscriber</c>) 15 after DDD-16 (the nine stock-document handler calls: four creates, submit, approve, reject, recall and cancel, taken over by <c>StockDocumentAuditSubscriber</c>) and 11 since DDD-17 (the posting and reversal handler calls, taken over by the same subscriber, and the two calls that wrote the closed row of an order that posting closes, taken over by <c>SalesOrderAuditSubscriber</c> and <c>PurchaseOrderAuditSubscriber</c>), and is 7 since DDD-24 (the three sign-in rows of the login handler and the one row of the own password change, taken over by <c>UserAuditSubscriber</c>); the subscribers sit in <c>Features/*/EventHandlers</c> and are not counted. The final allow-list is
/// import, attachment and logout, each of which is not an aggregate transition. A detector over fixture code proves the count is not vacuous.
/// </summary>
public class AuditThroughEventsOnlyTests
{
    /// <summary>The calls that remain. Lower it when a slice moves calls to a subscriber; a count above it is a new call that should be an event, a count below it means the slice forgot to lower this number.</summary>
    private const int Baseline = 7;

    private static readonly string[] CountedFolders = ["UseCases", "Services"];

    private static bool IsCounted(SourceFile file) =>
        file.Project == "Ims.Application" && file.Segments is ["Ims.Application", "Features", _, var folder, ..] && CountedFolders.Contains(folder);

    private static List<(string Where, string Text)> Calls() =>
        SourceFiles.All.Where(IsCounted)
            .SelectMany(f => AuditCalls.In(f.Root).Select(c => (Where: f.Line(c), Text: c.ToString().ReplaceLineEndings(" "))))
            .ToList();

    [Fact]
    public void AuditThroughEventsOnly()
    {
        var calls = Calls();

        if (calls.Count > Baseline)
            Verify.NoOffenders(calls.Select(c => c.Where),
                $"There are {calls.Count} audit.Record calls in Features/*/UseCases and Features/*/Services; the baseline is {Baseline}. Raise a domain event on the aggregate and let a subscriber in Features/<Feature>/EventHandlers write the row (AuditThroughEventsOnly):");

        Assert.True(calls.Count == Baseline, $"There are {calls.Count} audit.Record calls, fewer than the baseline {Baseline}: lower Baseline in {nameof(AuditThroughEventsOnlyTests)} so the ratchet keeps the gain.");
    }

    [Fact]
    public void TheRatchet_LooksAtTheFoldersThatHoldHandlersAndServices()
    {
        Assert.Contains(SourceFiles.All, f => IsCounted(f) && f.Segments[3] == "UseCases");
        Assert.Contains(SourceFiles.All, f => IsCounted(f) && f.Segments[3] == "Services");
        Assert.DoesNotContain(SourceFiles.All.Where(IsCounted), f => f.Segments[3] == "EventHandlers");
        Assert.NotEmpty(Calls());
    }

    [Fact]
    public void TheSubscribersOfTheSalesOrder_StageTheirRowsWithTheSameLiteral()
    {
        // The cost-visibility scan reads the text audit.Record(...): a subscriber keeps that literal so its payloads stay scanned.
        var subscriber = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Sales/EventHandlers/SalesOrderAuditSubscriber.cs");

        Assert.NotEmpty(AuditCalls.In(subscriber.Root));
    }

    [Fact]
    public void TheSubscriberOfThePriceList_StagesItsRowsWithTheSameLiteral()
    {
        var subscriber = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Sales/EventHandlers/PriceListAuditSubscriber.cs");

        Assert.Equal(4, AuditCalls.In(subscriber.Root).Count());   // created, updated, customer set, deleted
    }

    [Fact]
    public void TheSubscribersOfThePurchaseOrder_StageTheirRowsWithTheSameLiteral()
    {
        // DDD-12: the same literal, on a receiver named audit, so the cost-visibility scan still reads every payload the subscriber writes.
        var subscriber = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Purchasing/EventHandlers/PurchaseOrderAuditSubscriber.cs");

        var calls = AuditCalls.In(subscriber.Root).ToList();

        Assert.NotEmpty(calls);
        Assert.All(calls, c => Assert.StartsWith("audit.Record(", c.ToString()));
    }

    [Fact]
    public void TheSubscriberOfTheStockDocument_StagesItsRowsWithTheSameLiteral()
    {
        // DDD-16: the same literal, on a receiver named audit, so the cost-visibility scan still reads every payload the subscriber writes.
        var subscriber = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Documents/EventHandlers/StockDocumentAuditSubscriber.cs");

        var calls = AuditCalls.In(subscriber.Root).ToList();

        Assert.Equal(8, calls.Count);   // created, submitted, approved, rejected, recalled, cancelled, posted, reversed
        Assert.All(calls, c => Assert.StartsWith("audit.Record(", c.ToString()));
    }

    [Theory]
    [InlineData("Documents/UseCases/CreateDocument/CreateDocumentHandler.cs")]
    [InlineData("Documents/UseCases/SubmitDocument/SubmitDocumentHandler.cs")]
    [InlineData("Documents/UseCases/ApproveDocument/ApproveDocumentHandler.cs")]
    [InlineData("Documents/UseCases/RejectDocument/RejectDocumentHandler.cs")]
    [InlineData("Documents/UseCases/RecallDocument/RecallDocumentHandler.cs")]
    [InlineData("Documents/UseCases/CancelDocument/CancelDocumentHandler.cs")]
    [InlineData("Purchasing/UseCases/CreateReceiptFromPurchaseOrder/CreateReceiptFromPurchaseOrderHandler.cs")]
    [InlineData("Sales/UseCases/CreateDeliveryFromSalesOrder/CreateDeliveryFromSalesOrderHandler.cs")]
    [InlineData("Returns/UseCases/CreateReturn/CreateReturnHandler.cs")]
    public void TheStockDocumentHandlersOfDdd16_NoLongerStageAnAuditRow(string path)
    {
        var handler = SourceFiles.All.Single(f => f.RelativePath == $"Ims.Application/Features/{path}");

        Assert.Empty(AuditCalls.In(handler.Root));
    }

    [Theory]
    [InlineData("Documents/UseCases/PostDocument/PostDocumentHandler.cs")]
    [InlineData("Documents/UseCases/ReverseDocument/ReverseDocumentHandler.cs")]
    [InlineData("Sales/Services/SalesDeliveryPosting.cs")]
    [InlineData("Purchasing/Services/LinkedReceiptPosting.cs")]
    public void TheHandlersAndLinkServicesOfPostingAndReversal_NoLongerStageAnAuditRow(string path)
    {
        var file = SourceFiles.All.Single(f => f.RelativePath == $"Ims.Application/Features/{path}");

        Assert.Empty(AuditCalls.In(file.Root));
    }

    [Theory]
    [InlineData("Auth/UseCases/Login/LoginHandler.cs")]
    [InlineData("Auth/UseCases/ChangePassword/ChangePasswordHandler.cs")]
    public void TheSignInAndPasswordChangeHandlersOfDdd24_NoLongerStageAnAuditRow(string path)
    {
        var handler = SourceFiles.All.Single(f => f.RelativePath == $"Ims.Application/Features/{path}");

        Assert.Empty(AuditCalls.In(handler.Root));
    }

    [Fact]
    public void TheSubscriberOfTheUser_StagesItsRowsWithTheSameLiteral()
    {
        // DDD-15 and DDD-24: created, updated, and one shared call for the five rows about the person themselves (the own password change and the four sign-in rows).
        var subscriber = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Users/EventHandlers/UserAuditSubscriber.cs");

        var calls = AuditCalls.In(subscriber.Root).ToList();

        Assert.Equal(3, calls.Count);
        Assert.All(calls, c => Assert.StartsWith("audit.Record(", c.ToString()));
    }

    [Fact]
    public void TheSubscriberOfTheModuleSwitch_StagesItsRowWithTheSameLiteral()
    {
        var subscriber = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Modules/EventHandlers/ModuleSwitchAuditSubscriber.cs");

        Assert.NotEmpty(AuditCalls.In(subscriber.Root));
    }

    [Fact]
    public void TheModuleSwitchHandler_NoLongerStagesAnAuditRow()
    {
        var handler = SourceFiles.All.Single(f => f.RelativePath == "Ims.Application/Features/Modules/UseCases/SwitchModule/SwitchModuleHandler.cs");

        Assert.Empty(AuditCalls.In(handler.Root));
    }

    [Theory]
    [InlineData("class C { void M(IAuditTrail audit) { audit.Record(\"a\", \"b\", \"c\"); } }", 1)]
    [InlineData("class C { void M(IAuditTrail audit) { audit.Record(\"a\", \"b\", \"c\"); audit.Record(\"d\", \"e\", \"f\", after: new { X = 1 }); } }", 2)]
    [InlineData("class C(IAuditTrail audit) { void M() { if (x) audit.Record(\"a\", \"b\", \"c\"); } }", 1)]
    [InlineData("class C { void M() { this.audit.Record(\"a\", \"b\", \"c\"); } }", 1)]
    [InlineData("class C { void M() { _audit.Record(\"a\", \"b\", \"c\"); } }", 1)]
    [InlineData("class C { void M(IAuditTrail auditTrail) { auditTrail.Record(\"a\", \"b\", \"c\"); } }", 1)]
    public void TheDetector_FindsACallThatStagesAnAuditRow(string code, int expected) =>
        Assert.Equal(expected, AuditCalls.In(CSharpSyntaxTree.ParseText(code).GetRoot()).Count());

    [Theory]
    [InlineData("class C { void M() { var s = \"audit.Record(x)\"; /* audit.Record(x) */ } }")]
    [InlineData("class C { void M(IJournal journal) { journal.Record(\"a\"); } }")]
    [InlineData("class C { void M(IAuditTrail audit) { audit.Flush(); } }")]
    [InlineData("class C { void M() { Record(\"a\"); } }")]
    [InlineData("class C { public void Record(string action) { } }")]
    [InlineData("class C { void M(IRepository<AuditLog> logs) { logs.Add(AuditLog.Record(who, a, t, id, null, null, now)); } }")]   // the row factory of the log itself is not a call that stages an audit event
    public void TheDetector_IgnoresEverythingElse(string code) =>
        Assert.Empty(AuditCalls.In(CSharpSyntaxTree.ParseText(code).GetRoot()));

    private static class AuditCalls
    {
        /// <summary>An invocation of <c>Record</c> on a receiver named <c>audit</c> or <c>auditTrail</c> (with or without a leading underscore or <c>this.</c>): the <c>IAuditTrail</c> a handler holds. <c>AuditLog.Record</c> is the row factory, not a call.</summary>
        public static IEnumerable<InvocationExpressionSyntax> In(SyntaxNode root) =>
            root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Record" } member && ReceiverName(member.Expression).TrimStart('_') is var name
                            && (name.Equals("audit", StringComparison.OrdinalIgnoreCase) || name.Equals("auditTrail", StringComparison.OrdinalIgnoreCase)));

        private static string ReceiverName(ExpressionSyntax receiver) => receiver switch
        {
            IdentifierNameSyntax name => name.Identifier.Text,
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            _ => ""
        };
    }
}
