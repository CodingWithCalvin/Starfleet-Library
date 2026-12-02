using Azure;
using Azure.Communication.Email;
using Azure.Identity;

namespace StarfleetLibrary.Server;

public interface IAccountEmailSender
{
    Task SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken = default);
}

public static class AccountEmailRegistration
{
    public static IServiceCollection AddAccountEmail(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddSingleton<IAccountEmailSender>(_ =>
            new AzureAccountEmailSender(configuration["Email:Endpoint"], configuration["Email:SenderAddress"]));
    }
}

internal sealed class AzureAccountEmailSender : IAccountEmailSender
{
    private readonly EmailClient? client;
    private readonly string? senderAddress;

    public AzureAccountEmailSender(string? endpoint, string? senderAddress)
    {
        this.senderAddress = senderAddress;
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            client = new EmailClient(uri, new DefaultAzureCredential());
        }
    }

    public async Task SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken = default)
    {
        if (client is null || string.IsNullOrWhiteSpace(senderAddress))
        {
            throw new InvalidOperationException("Email:Endpoint and Email:SenderAddress must be configured for account email.");
        }

        var message = new EmailMessage(senderAddress, recipient, new EmailContent(subject) { PlainText = text });
        await client.SendAsync(WaitUntil.Started, message, cancellationToken);
    }
}
