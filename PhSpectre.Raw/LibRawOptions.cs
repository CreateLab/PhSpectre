namespace PhSpectre.Raw;

public sealed record LibRawOptions(bool Mobile = false, Func<long>? AvailableMemory = null);
