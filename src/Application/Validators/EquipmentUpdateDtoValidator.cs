using FluentValidation;

namespace Application.Validators;

public class EquipmentUpdateDtoValidator : AbstractValidator<EquipmentUpdateDto>
{
    public EquipmentUpdateDtoValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Name is required.")
            .MaximumLength(200).WithMessage("Name must not exceed 200 characters.");
    }
}