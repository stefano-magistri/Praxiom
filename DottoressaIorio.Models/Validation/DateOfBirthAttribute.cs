using System.ComponentModel.DataAnnotations;

namespace DottoressaIorio.Models.Validation;

public sealed class DateOfBirthAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext context)
    {
        if (value is not DateTime birthDate) return ValidationResult.Success; // Handled by Required.

        var message = birthDate.Year < 1900
            ? "La data di nascita non può essere precedente al 01/01/1900."
            : birthDate.Date > DateTime.Today
                ? "La data di nascita non può essere futura."
                : null;

        return message is null ? ValidationResult.Success : new ValidationResult(message, [context.MemberName!]);
    }
}
