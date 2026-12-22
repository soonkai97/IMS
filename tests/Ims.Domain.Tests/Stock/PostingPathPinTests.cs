using System.Globalization;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-21 pin: what the posting path writes, to the last place and the last digit of scale, written BEFORE the signatures of the balance, the ledger entry, the strategies, the context and the costing policy take
/// <see cref="Quantity"/> and <see cref="UnitCost"/>. It uses the engine only (documents in, balances in, ledger entries and balances out), so it compiles on both sides of that change and the numbers are the ones of
/// <c>main</c>: awkward costs (ten places), a conversion that is not exact, an average that comes back after a reversal that is not the latest receipt, a below-zero issue under an override, and every refusal with its sentence.
/// The stock oracle and <c>ReferenceParityTests</c> are the wide net; this is the one that names the numbers.
/// </summary>
public class PostingPathPinTests
{
    private const int ProductId = 5;

    private readonly PostingEngine _engine = NewEngine();
    private readonly Product _product = NewProduct(id: ProductId, cartonFactor: 12m);
    private readonly StockBalance _balance = StockBalance.OpenFor(ProductId, 1);
    private readonly List<string> _trace = [];

    private static string N(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static StockDocumentLine Lined(StockDocument doc)
    {
        for (var i = 0; i < doc.Lines.Count; i++) doc.Lines[i].WithId(doc.Id * 100 + i + 1);
        return doc.Lines[0];
    }

    private string Last() => _balance.LastReceiptLineId?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private void Snapshot(string step, PostingContext ctx, StockDocumentLine line)
    {
        var rows = string.Join(" ; ", ctx.Entries.Select(e => $"{e.Reason} {N(e.QtyDelta)} -> {N(e.BalanceAfter)} @ {N(e.UnitCost)}"));
        _trace.Add($"{step}: {rows} | balance {N(_balance.QtyOnHand)} @ {N(_balance.AvgCost)} last {Last()} | line {N(line.UnitCost)} amount {N(line.Amount)} entered {N(line.EnteredUnitCost)} | override {ctx.OverrideUsed}");
    }

    private StockDocument Receive(string step, int id, decimal qty, decimal cost, int? uomId = null)
    {
        var doc = StockDocument.Create(DocumentType.Receipt, NewWarehouse(), NewSupplier(), null, null, Creator, Now).WithId(id);
        doc.AddLines([NewLine(_product, DocumentType.Receipt, qty, cost, uomId, lineId: 1)]);
        var line = Lined(doc);
        doc.Submitted();
        var ctx = NewContext(doc);
        _engine.Post(doc, Balances(_balance), ctx);
        Snapshot(step, ctx, line);
        return doc;
    }

    private StockDocument Issue(string step, int id, decimal qty, bool negative = false)
    {
        var doc = NewIssue(id, (_product, qty));
        var line = Lined(doc);
        if (negative) doc.ApprovedWithOverride("the customer is collecting today"); else doc.Submitted();
        var ctx = NewContext(doc, allowNegative: negative, canOverride: negative);
        _engine.Post(doc, Balances(_balance), ctx);
        Snapshot(step, ctx, line);
        return doc;
    }

    private void Reverse(string step, StockDocument doc, bool negative = false)
    {
        var ctx = NewContext(doc, negative);
        _engine.Reverse(doc, Balances(_balance), ctx);
        Snapshot(step, ctx, doc.Lines[0]);
    }

    private void Refused(string step, Action act)
    {
        var e = Assert.ThrowsAny<DomainException>(act);
        _trace.Add($"{step}: {e.GetType().Name} {e.Message} | balance {N(_balance.QtyOnHand)} @ {N(_balance.AvgCost)} last {Last()}");
    }

    [Fact]
    public void ReceiptsIssuesAndTheirReversals_WriteTheSameLedgerRowsAndBalancesAsBefore()
    {
        var r1 = Receive("R1 10 pcs at 3.00", 1, 10m, 3.00m);
        var r2 = Receive("R2 0.3333 carton at 10.00", 2, 0.3333m, 10.00m, CartonId);   // 3.9996 pieces: the cost per piece is not exact
        var r3 = Receive("R3 20 pcs at 4.37", 3, 20m, 4.37m);
        var i1 = Issue("I1 issue 7.5", 4, 7.5m);
        var r4 = Receive("R4 2.5 pcs at 9.99", 5, 2.5m, 9.99m);
        Reverse("reverse R3 (R4 came after it)", r3);
        Reverse("reverse I1 (stock comes back at the cost it left at)", i1);
        var deficits = _engine.FindReversalDeficits(r2, Balances(_balance), Settings());
        _trace.Add($"deficits of R2: [{string.Join(",", deficits.Select(d => $"{d.Key}={N(d.Value)}"))}]");
        Reverse("reverse R4", r4);
        Reverse("reverse R2", r2);
        Reverse("reverse R1", r1);

        Assert.Equal(Expected.ReplaceLineEndings("\n"), string.Join("\n", _trace));
    }

    [Fact]
    public void ABelowZeroIssueUnderAnOverrideAndTheReversalAfterIt_WriteTheSameRows()
    {
        Receive("R1 4 pcs at 2.50", 1, 4m, 2.50m);
        var i1 = Issue("I1 issue 9 with override", 2, 9m, negative: true);
        Receive("R2 10 pcs at 6.00 (stock is -5)", 3, 10m, 6.00m);
        Reverse("reverse I1 (stock comes back)", i1, negative: true);

        Assert.Equal(ExpectedBelowZero.ReplaceLineEndings("\n"), string.Join("\n", _trace));
    }

    [Fact]
    public void AReceiptThatIsTheLatestAndIsReversed_RestoresTheAverageToTheLastPlace()
    {
        // 7 on hand at an average that has ten places; a receipt at another cost moves it; taking the receipt back puts the stored average exactly where it was (BR-05).
        var start = NewBalance(ProductId, 7m, 4.3333333333m);
        var receipt = NewReceipt(6, (_product, 13m, 9.99m));
        Lined(receipt);
        receipt.Submitted();
        _engine.Post(receipt, Balances(start), NewContext(receipt));
        Assert.NotEqual(4.3333333333m, start.AvgCost);

        _engine.Reverse(receipt, Balances(start), NewContext(receipt));

        Assert.Equal(4.3333333333m, start.AvgCost);
        Assert.Equal(7m, start.QtyOnHand);
        Assert.Null(start.LastReceiptLineId);   // the receipt is no longer the latest stock-in: the one before it (none) is
    }

    [Fact]
    public void TheRefusals_KeepTheirTypeAndTheirSentence()
    {
        var r1 = Receive("R1 5 pcs at 2.00", 1, 5m, 2.00m);
        var docShort = NewIssue(2, (_product, 6m));
        Lined(docShort);
        docShort.Submitted();
        var docNeedsSupervisor = NewIssue(3, (_product, 6m));
        Lined(docNeedsSupervisor);
        docNeedsSupervisor.ApprovedWithOverride("collecting");
        var docNoReason = NewIssue(4, (_product, 6m));
        Lined(docNoReason);
        docNoReason.Submitted(requiresApproval: false);
        var draft = NewReceipt(8, (_product, 1m, 1m));

        Refused("issue 6 of 5, negative stock off", () => _engine.Post(docShort, Balances(_balance), NewContext(docShort)));
        Refused("issue 6 of 5, negative stock on, not a supervisor", () => _engine.Post(docNeedsSupervisor, Balances(_balance), NewContext(docNeedsSupervisor, allowNegative: true, canOverride: false)));
        Refused("issue 6 of 5, supervisor, no reason was recorded", () => _engine.Post(docNoReason, Balances(_balance), NewContext(docNoReason, allowNegative: true, canOverride: true)));
        Refused("a draft", () => _engine.Post(draft, Balances(_balance), NewContext(draft)));
        Issue("I9 issue 5 (all of it)", 9, 5m);
        Refused("reverse R1 with nothing left, negative stock off", () => _engine.Reverse(r1, Balances(_balance), NewContext(r1)));
        Reverse("reverse R1 with nothing left, negative stock on", r1, negative: true);

        Assert.Equal(ExpectedRefusals.ReplaceLineEndings("\n"), string.Join("\n", _trace));
    }

    private const string Expected = """
        R1 10 pcs at 3.00: Receipt 10 -> 10 @ 3.00 | balance 10 @ 3.00 last 101 | line 3.00 amount 30.00 entered 3.00 | override False
        R2 0.3333 carton at 10.00: Receipt 3.9996 -> 13.9996 @ 0.8333333333 | balance 13.9996 @ 2.3809965999 last 201 | line 0.8333333333 amount 3.33 entered 10.00 | override False
        R3 20 pcs at 4.37: Receipt 20 -> 33.9996 @ 4.37 | balance 33.9996 @ 3.5510123649 last 301 | line 4.37 amount 87.40 entered 4.37 | override False
        I1 issue 7.5: Issue -7.5 -> 26.4996 @ 3.5510123649 | balance 26.4996 @ 3.5510123649 last 301 | line 3.5510123649 amount 26.63 entered 3.55 | override False
        R4 2.5 pcs at 9.99: Receipt 2.5 -> 28.9996 @ 9.99 | balance 28.9996 @ 4.1061051623 last 501 | line 9.99 amount 24.98 entered 9.99 | override False
        reverse R3 (R4 came after it): Reversal -20 -> 8.9996 @ 4.37 | balance 8.9996 @ 3.5196461248 last - | line 4.37 amount 87.40 entered 4.37 | override False
        reverse I1 (stock comes back at the cost it left at): Reversal 7.5 -> 16.4996 @ 3.5510123649 | balance 16.4996 @ 3.5339038523 last 401 | line 3.5510123649 amount 26.63 entered 3.55 | override False
        deficits of R2: []
        reverse R4: Reversal -2.5 -> 13.9996 @ 9.99 | balance 13.9996 @ 2.3809966000 last - | line 9.99 amount 24.98 entered 9.99 | override False
        reverse R2: Reversal -3.9996 -> 10.0000 @ 0.8333333333 | balance 10.0000 @ 3.0000000001 last - | line 0.8333333333 amount 3.33 entered 10.00 | override False
        reverse R1: Reversal -10 -> 0.0000 @ 3.00 | balance 0.0000 @ 3.0000000001 last - | line 3.00 amount 30.00 entered 3.00 | override False
        """;

    private const string ExpectedBelowZero = """
        R1 4 pcs at 2.50: Receipt 4 -> 4 @ 2.50 | balance 4 @ 2.50 last 101 | line 2.50 amount 10.00 entered 2.50 | override False
        I1 issue 9 with override: Issue -9 -> -5 @ 2.50 | balance -5 @ 2.50 last 101 | line 2.50 amount 22.50 entered 2.50 | override True
        R2 10 pcs at 6.00 (stock is -5): Receipt 10 -> 5 @ 6.00 | balance 5 @ 6.00 last 301 | line 6.00 amount 60.00 entered 6.00 | override False
        reverse I1 (stock comes back): Reversal 9 -> 14 @ 2.50 | balance 14 @ 3.75 last 201 | line 2.50 amount 22.50 entered 2.50 | override False
        """;

    private const string ExpectedRefusals = """
        R1 5 pcs at 2.00: Receipt 5 -> 5 @ 2.00 | balance 5 @ 2.00 last 101 | line 2.00 amount 10.00 entered 2.00 | override False
        issue 6 of 5, negative stock off: InsufficientStockException Insufficient stock for product 5 in warehouse 1: available 5, requested 6. | balance 5 @ 2.00 last 101
        issue 6 of 5, negative stock on, not a supervisor: DomainException Posting below zero stock needs a supervisor override. | balance 5 @ 2.00 last 101
        issue 6 of 5, supervisor, no reason was recorded: DomainException Posting below zero stock needs an override reason, which the approver gives when approving. | balance 5 @ 2.00 last 101
        a draft: DomainException A document in status Draft cannot be posted. | balance 5 @ 2.00 last 101
        I9 issue 5 (all of it): Issue -5 -> 0 @ 2.00 | balance 0 @ 2.00 last 101 | line 2.00 amount 10.00 entered 2.00 | override False
        reverse R1 with nothing left, negative stock off: InsufficientStockException Insufficient stock for product 5 in warehouse 1: available 0, requested 5. | balance 0 @ 2.00 last 101
        reverse R1 with nothing left, negative stock on: Reversal -5 -> -5 @ 2.00 | balance -5 @ 2.00 last - | line 2.00 amount 10.00 entered 2.00 | override False
        """;
}
