namespace Ims.Domain;

/// <summary>
/// A Draft was submitted. Carries what the audit row of a submit prints: the status change, the flags the document holds after the submit and the total amount of its lines. The amount is a <c>decimal</c> exactly as
/// the lines summed it, NOT a <see cref="Money"/>: the audit row prints a decimal at the scale it has, and a line that was capped at <see cref="Limits.MaxLineAmount"/> (a whole number) is printed without places,
/// which a <see cref="Money"/> (always two) would change.
/// </summary>
public sealed record StockDocumentSubmitted(string No, DocumentStatus StatusBefore, DocumentStatus StatusAfter, bool RequiresApproval, bool IsLarge, bool RequiresOverride, decimal Amount) : IDomainEvent;
