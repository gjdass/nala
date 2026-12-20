namespace Nala.Core.Entries;

/// <summary>An inclusive start and exclusive end. Either bound can be open.</summary>
public sealed record EntryRange<T>(T? From, T? To) where T : struct;
