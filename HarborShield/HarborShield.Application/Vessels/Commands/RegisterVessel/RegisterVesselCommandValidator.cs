using FluentValidation;
using HarborShield.Domain.Vessels;

namespace HarborShield.Application.Vessels.Commands.RegisterVessel;

public class RegisterVesselCommandValidator : AbstractValidator<RegisterVesselCommand>
{
    public RegisterVesselCommandValidator()
    {
        RuleFor(c => c.ImoNumber).NotEmpty().MaximumLength(20);
        RuleFor(c => c.Name).NotEmpty().MaximumLength(200);
        RuleFor(c => c.FlagCountry).NotEmpty().MaximumLength(100);
        RuleFor(c => c.DeclaredType).Must(t => t is null || VesselTypes.All.Contains(t))
            .WithMessage($"DeclaredType must be one of: {string.Join(", ", VesselTypes.All)}");
        RuleFor(c => c.Mmsi).InclusiveBetween(100_000_000, 999_999_999).When(c => c.Mmsi is not null);
    }
}
