namespace Nala.Core.Entries;

/// <summary>A bounded history query, with an inclusive start and exclusive end.</summary>
public sealed record EntryRange<T>(T From, T To);
