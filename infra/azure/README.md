# Azure deployment

This environment is the replacement account/community service. Deploy it alongside the legacy library until the import and all clients have been verified. The website and API share one HTTPS origin. Account libraries are private hosted data; approved definitions and artwork are public.

## Resources

`main.bicep` provisions a Linux .NET 10 App Service (B1 by default), Azure SQL Basic, private Blob Storage, a Key Vault encryption key and managed-identity permissions. An optional `dnsZoneName` creates an Azure DNS zone. Choose a region with available App Service quota in the intended subscription before creating resources. Pricing varies by region and usage.

Every Azure command should specify the intended subscription. Keep actual subscription IDs, tenant IDs, object IDs, deployment outputs and provider credentials in your own deployment configuration; never commit them to a fork.

```powershell
$subscription = '<your subscription ID>'
$group = 'rg-starfleet-library'
$location = '<your chosen region>'
az group create --subscription $subscription --name $group --location $location
az deployment group validate --subscription $subscription --resource-group $group --template-file infra/azure/main.bicep --parameters location=$location sqlAdministratorObjectId='<your Entra user object ID>' sqlAdministratorDisplayName='<your name>'
az deployment group create --subscription $subscription --resource-group $group --name starfleet-community --template-file infra/azure/main.bicep --parameters location=$location sqlAdministratorObjectId='<your Entra user object ID>' sqlAdministratorDisplayName='<your name>' dnsZoneName='<your domain>'
```

The server uses its managed identity to access SQL, covers and the protected cookie key ring. It has data access, not schema-administration permissions. Provision migrations with a separate database administrator identity. SQL accepts Entra authentication only. The template allows Azure-origin connections through its SQL firewall; local administration needs a temporary rule restricted to the administrator's current IP, removed when finished.

## Database and first owner

Run `dotnet tool restore`, then use `dotnet ef migrations script --idempotent --project src/StarfleetLibrary.Server` to review schema changes. The administration tool reads `STARFLEET_SQL_CONNECTION` and `STARFLEET_SQL_ACCESS_TOKEN` from its process environment. Obtain a short-lived database token from `az account get-access-token --subscription <id> --resource https://database.windows.net/`; do not print or persist it. The connection string should name your SQL server/database and require encryption, without a password or competing authentication setting.

```powershell
dotnet run --project tools/StarfleetLibrary.Admin -- migrate
dotnet run --project tools/StarfleetLibrary.Admin -- grant-service '<app managed identity client ID>'
```

After signing in through a configured provider, use `list-members` to identify your exact member record, then `grant-owner '<member ID>'`. This requires SQL administrator access and writes an audit event. App users cannot call it through the website. Owners can manage administrator roles from Administration; personal libraries are not shown there.

## Domain and HTTPS

At the registrar, delegate your domain to the four nameservers returned by Azure DNS. Create an apex A record for the app's inbound IP, a `www` CNAME to its default hostname, and `asuid`/`asuid.www` TXT records containing its custom-domain verification ID. Use `az webapp config hostname get-external-ip` and `az webapp show` to retrieve these values from your deployment. Bind each hostname to the app, provision App Service managed certificates, and enable SNI TLS. Set `Site__Origin` to the canonical HTTPS origin; browser visits to its `www` alias redirect there before sign-in. Keep provider callback URLs aligned with that origin. Forks must also change `AccountApi.DefaultOrigin` in `src/StarfleetLibrary.Accounts/AccountApi.cs` to their own service before building native clients.

## External sign-in providers

Configure only the providers you have registered. Unconfigured providers are omitted from the sign-in page; there is no email/password fallback. All callbacks return to the hosted service, including Windows and iPhone sign-in. Native applications contain no provider secrets.

| Provider | Callback path | Configuration keys |
| --- | --- | --- |
| Google | `/signin-google` | `Authentication__Google__ClientId`, `Authentication__Google__ClientSecret` |
| Microsoft | `/signin-microsoft` | `Authentication__Microsoft__ClientId`, `Authentication__Microsoft__ClientSecret` |
| GitHub | `/signin-github` | `Authentication__GitHub__ClientId`, `Authentication__GitHub__ClientSecret` |
| Apple | `/signin-apple` | `Authentication__Apple__ClientId`, `Authentication__Apple__TeamId`, `Authentication__Apple__KeyId`, `Authentication__Apple__PrivateKey` |

Microsoft registrations should support the intended work/school and personal Microsoft accounts. Apple requires the appropriate developer registration, Services ID and signing key. Store production secrets in Key Vault and use App Service Key Vault references. Keep private keys out of source control and logs. Linking another provider requires signing in to the existing account first; matching email addresses do not automatically merge accounts.

Use `dotnet publish src/StarfleetLibrary.Server -c Release -o artifacts/server` to produce the deployment package. The GitHub Actions service workflow builds/tests this artifact; deployments require your own Azure credentials or federated GitHub identity. Avoid publishing database exports, test fixtures or files from `work/`.

## Local development and verification

`dotnet run --project src/StarfleetLibrary.Server` uses a local SQLite development database and private local cover files. It will not contact a production database unless one is explicitly configured. Production requires Azure SQL and persistent data-protection storage. For local provider login, use an HTTPS development origin and register its callback separately.

```powershell
dotnet run --project tests/StarfleetLibrary.Server.Tests -c Release
dotnet run --project tests/StarfleetLibrary.Core.Tests -c Release
cd tests/browser
npm ci
npx playwright install chromium
npm test
```

The browser tests start an isolated fixture database, run the backend checks, then use short-lived fixture cookies for simulated members. They do not use real provider credentials or personal catalogs. Fixture files remain under ignored `work/`; production contains no test login route.
