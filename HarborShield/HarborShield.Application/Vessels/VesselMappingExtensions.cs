using HarborShield.Contracts.Vessels;
using HarborShield.Domain.Vessels;

namespace HarborShield.Application.Vessels;

public static class VesselMappingExtensions
{
    public static VesselResponse ToResponse(this Vessel v) =>
        new(v.Id, v.ImoNumber, v.Name, v.FlagCountry, v.DeclaredType, v.Mmsi, v.CreatedAt);
}
