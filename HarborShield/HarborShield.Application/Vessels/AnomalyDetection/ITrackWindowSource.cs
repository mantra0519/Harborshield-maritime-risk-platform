using HarborShield.Domain.Vessels;

namespace HarborShield.Application.Vessels.AnomalyDetection;

public interface ITrackWindowSource
{
    Task<IReadOnlyList<VesselPositionEvent>> GetWindowAsync(Guid vesselId, DateTimeOffset upTo, CancellationToken cancellationToken);
}
