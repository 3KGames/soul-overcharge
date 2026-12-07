using System.Collections.Generic;

namespace Game.Road.Core.Bake
{
    /// <summary>
    /// Road graph validation result.
    /// </summary>
    public struct ValidationResult
    {
        public readonly List<string> Errors;
        public readonly List<string> Warnings;

        public bool IsValid => Errors.Count == 0;

        public ValidationResult(List<string> errors, List<string> warnings)
        {
            Errors = errors ?? new List<string>();
            Warnings = warnings ?? new List<string>();
        }

        public static ValidationResult Valid(List<string> warnings = null)
        {
            return new ValidationResult(new List<string>(), warnings ?? new List<string>());
        }

        public static ValidationResult Invalid(List<string> errors, List<string> warnings = null)
        {
            return new ValidationResult(errors, warnings ?? new List<string>());
        }

        public void AddError(string error) => Errors.Add(error);
        public void AddWarning(string warning) => Warnings.Add(warning);

        public override string ToString()
        {
            if (IsValid)
            {
                if (Warnings.Count > 0)
                    return $"Valid ({Warnings.Count} warnings)";
                return "Valid";
            }
            return $"Invalid ({Errors.Count} errors, {Warnings.Count} warnings)";
        }
    }
}