namespace Mailboat.Sample;

public sealed record ReceiptModel(string Number, string Address, IReadOnlyList<ReceiptLine> Lines);

public sealed record ReceiptLine(string Name, decimal Amount);
