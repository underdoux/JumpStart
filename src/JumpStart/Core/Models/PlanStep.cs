using JumpStart.Core.Enums;

namespace JumpStart.Core.Models;

/// <summary>
/// One filesystem step of a planned operation. Planning never performs it.
/// </summary>
/// <param name="Kind">The step kind.</param>
/// <param name="SourcePath">The file to move; null for <see cref="PlanStepKind.CreateDirectory"/>.</param>
/// <param name="DestinationPath">The folder to create or the file's new path.</param>
public sealed record PlanStep(PlanStepKind Kind, string? SourcePath, string DestinationPath);
