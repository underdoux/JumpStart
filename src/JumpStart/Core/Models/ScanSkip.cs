using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// An entry the scanner left out, and why.
/// </summary>
/// <param name="Path">The full path.</param>
/// <param name="Reason">The reason.</param>
public sealed record ScanSkip(string Path, ScanSkipReason Reason);
