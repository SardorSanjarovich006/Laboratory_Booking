namespace LaboratoryBooking.Services;

public sealed class CertificateExpirationWorker : BackgroundService
{
    private readonly AbacPolicyService _policy;

    public CertificateExpirationWorker(AbacPolicyService policy)
    {
        _policy = policy;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            _policy.RevokeExpiredCertificates();
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}
