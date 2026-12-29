using System.Collections.Immutable;

namespace OpenSSH_GUI.SshConfig.Models;

/// <summary>
///     Base record for a <c>Host</c> or <c>Match</c> block within an SSH configuration file.
///     A block encompasses all directives from its header line to the next block header or end of file.
/// </summary>
public abstract record SshBlock
{
    private protected SshBlock(
        ImmutableArray<SshLineItem> items,
        int lineNumber,
        string? headerComment)
    {
        Items = items;
        LineNumber = lineNumber;
        HeaderComment = headerComment;
    }

    /// <summary>
    ///     Gets the configuration items (directives, comments, blank lines) contained within this block,
    ///     in document order.
    /// </summary>
    public ImmutableArray<SshLineItem> Items { get; init; }

    /// <summary>
    ///     Gets the 1-based line number of the block's header line in the source file.
    /// </summary>
    public int LineNumber { get; init; }

    /// <summary>
    ///     Gets the trailing inline comment from the header line,
    ///     including the leading <c>#</c>, or <see langword="null" /> if none was present.
    /// </summary>
    public string? HeaderComment { get; init; }

    /// <summary>
    ///     Returns all <see cref="SshConfigEntry" /> items within this block,
    ///     optionally filtered to a specific keyword.
    /// </summary>
    /// <param name="key">
    ///     Case-insensitive keyword to filter on,
    ///     or <see langword="null" /> to return all entries.
    /// </param>
    public IEnumerable<SshConfigEntry> GetEntries(string? key = null)
    {
        return Items
            .OfType<SshConfigEntry>()
            .Where(e => key is null || e.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Returns the first <see cref="SshConfigEntry" /> whose key matches <paramref name="key" />,
    ///     or <see langword="null" /> if none exists.
    /// </summary>
    public SshConfigEntry? GetEntry(string key)
    {
        return Items
            .OfType<SshConfigEntry>()
            .FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
///     Represents a <c>Host</c> block whose directives apply to connections whose target hostname
///     matches at least one of the declared patterns (and no negated patterns).
/// </summary>
public sealed record SshHostBlock : SshBlock
{
    /// <param name="patterns">Hostname patterns from the <c>Host</c> line.</param>
    /// <param name="items">Block contents.</param>
    /// <param name="lineNumber">1-based header line number.</param>
    /// <param name="headerComment">Optional trailing comment from the header.</param>
    public SshHostBlock(
        ImmutableArray<string> patterns,
        ImmutableArray<SshLineItem> items,
        int lineNumber,
        string? headerComment)
        : base(items, lineNumber, headerComment) => Patterns = patterns;

    /// <summary>
    ///     Gets the hostname patterns declared on the <c>Host</c> header line.
    ///     <para>
    ///         Patterns may contain <c>*</c> (any sequence) and <c>?</c> (any single character) wildcards,
    ///         and may be prefixed with <c>!</c> to negate the match.
    ///         <c>Host *</c> matches all connections.
    ///     </para>
    /// </summary>
    public ImmutableArray<string> Patterns { get; init; }

    /// <inheritdoc />
    public override string ToString() => $"Host {string.Join(' ', Patterns)}";
}

/// <summary>
///     Represents a <c>Match</c> block whose directives apply only when all specified criteria are satisfied.
/// </summary>
public sealed record SshMatchBlock : SshBlock
{
    /// <param name="criteria">Match criteria from the <c>Match</c> header line.</param>
    /// <param name="items">Block contents.</param>
    /// <param name="lineNumber">1-based header line number.</param>
    /// <param name="headerComment">Optional trailing comment from the header.</param>
    public SshMatchBlock(
        ImmutableArray<SshMatchCriterion> criteria,
        ImmutableArray<SshLineItem> items,
        int lineNumber,
        string? headerComment)
        : base(items, lineNumber, headerComment) => Criteria = criteria;

    /// <summary>
    ///     Gets the criteria that must all be satisfied simultaneously for this block to apply.
    ///     Evaluated in document order; the first non-matching criterion short-circuits evaluation.
    /// </summary>
    public ImmutableArray<SshMatchCriterion> Criteria { get; init; }

    /// <inheritdoc />
    public override string ToString() { return $"Match {string.Join(' ', Criteria.Select(static c => c.ToString()))}"; }
}