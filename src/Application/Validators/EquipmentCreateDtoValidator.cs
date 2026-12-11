using FluentValidation;

namespace Application.Validators;

public class EquipmentCreateDtoValidator : AbstractValidator<EquipmentCreateDto>
{
    public EquipmentCreateDtoValidator()
    {
        RuleFor(x => x.PlantId)
            .NotEmpty().WithMessage("PlantId is required.")
            .NotEqual(Guid.Empty).WithMessage("PlantId must be a valid non-empty GUID.");

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Name is required.")
            .MaximumLength(200).WithMessage("Name must not exceed 200 characters.");
    }
}