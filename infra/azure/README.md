# Azure deployment

This environment is the replacement account/community service. Deploy it alongside the legacy library until the import and all clients have been verified. The website and API share one HTTPS origin. Account libraries are private hosted data; approved definitions and artwork are public.

## Resources

`main.bicep` provisions a Linux .NET 10 App Service (B1 by default), Azure SQL Basic, private Blob Storage, a Key Vault encryption key and managed-identity permissions. An optional `dnsZoneName` creates an Azure DNS zone. Choose a region with available App Service quota in the intended subscription before creating resources. Pricing varies by region and usage.

Every Azure command should specify the intended subscription. Keep actual subscription IDs, tenant IDs, object IDs, deployment outputs and secrets in your own deployment configuration; never commit them to a fork.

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

After verifying your email and signing in, use `list-members` to identify your exact member record, then `grant-owner '<member ID>'`. This requires SQL administrator access and writes an audit event. App users cannot call it through the website. Owners can manage administrator roles from Administration; personal libraries are not shown there.

## Domain and HTTPS

At the registrar, delegate your domain to the four nameservers returned by Azure DNS. Create an apex A record for the app's inbound IP, a `www` CNAME to its default hostname, and `asuid`/`asuid.www` TXT records containing its custom-domain verification ID. Use `az webapp config hostname get-external-ip` and `az webapp show` to retrieve these values from your deployment. Bind each hostname to the app, provision App Service managed certificates, and enable SNI TLS. Set `Site__Origin` to the canonical HTTPS origin; browser visits to its `www` alias redirect there before sign-in. Account verification and recovery links use that origin. Forks must also change `AccountApi.DefaultOrigin` in `src/StarfleetLibrary.Accounts/AccountApi.cs` to their own service before building native clients.

## Email and password

Website and native sign-in use the same Azure service. **Create an account** emails a single-use link. Opening it lets the mailbox owner choose a password. **Forgot password?** emails a reset link. Password resets revoke existing device sessions.

Use the website's domain for the sender address. The first template creates the Email Communication Service and registers a customer-managed domain. Keep `$senderDomain` equal to the canonical website hostname.

```powershell
$senderDomain = '<your website domain>'
$domain = az deployment group create --subscription $subscription --resource-group $group --name starfleet-email-domain --template-file infra/azure/account-email-domain.bicep --parameters senderDomainName=$senderDomain --query properties.outputs --output json | ConvertFrom-Json
$domain.verificationRecords.value
```

At your DNS provider, add Azure's ownership TXT and both DKIM CNAME records. Add the SPF TXT policy if your domain has none. If the domain already has an SPF policy, merge Azure's required sender with the existing policy so the domain has one SPF record. In the Email Communication Service, start verification under **Provision domains**. Continue when ownership, SPF, DKIM and DKIM2 all show **Verified**. [Microsoft's DNS verification guide](https://learn.microsoft.com/en-us/azure/communication-services/quickstarts/email/add-custom-verified-domains)

The second template connects the verified domain, sets the sender display name to **Starfleet Library**, and grants the web app's managed identity permission to send account mail. Supply the same `senderDomainName` on subsequent deployments. Azure meters delivery by usage. [Email pricing](https://learn.microsoft.com/en-us/azure/communication-services/concepts/email-pricing)

```powershell
$mail = az deployment group create --subscription $subscription --resource-group $group --name starfleet-account-email --template-file infra/azure/account-email.bicep --parameters webAppName=$appName senderDomainName=$senderDomain --query properties.outputs --output json | ConvertFrom-Json
az webapp config appsettings set --subscription $subscription --resource-group $group --name $appName --settings "Site__Origin=https://$senderDomain/" "Email__Endpoint=$($mail.endpoint.value)" "Email__SenderAddress=$($mail.senderAddress.value)" --output none
```

Reapply these settings after redeploying the base App Service template. Test registration and recovery with an inbox you control.

For a member migrating from the previous login system, open **Account** while signed in and set up an email and password. A database administrator can also reserve an address for the exact existing member before they use **Create an account**. Verify the member and mailbox first, especially for an owner. The mailbox owner chooses the password after opening the verification link.

```powershell
dotnet run --project tools/StarfleetLibrary.Admin -- reserve-email '<existing member ID>' '<confirmed email>'
```

Use `dotnet publish src/StarfleetLibrary.Server -c Release -o artifacts/server` to produce the deployment package. The GitHub Actions service workflow builds/tests this artifact; deployments require your own Azure credentials or federated GitHub identity. Avoid publishing database exports, test fixtures or files from `work/`.

## Local development and verification

`dotnet run --project src/StarfleetLibrary.Server` uses a local SQLite development database and private local cover files. It will not contact a production database unless one is explicitly configured. Production requires Azure SQL and persistent data-protection storage. For manual registration and recovery in development, configure the email endpoint, sender address and a local Azure identity with send permission. The automated tests use an isolated in-memory mailbox.

```powershell
dotnet run --project tests/StarfleetLibrary.Server.Tests -c Release
dotnet run --project tests/StarfleetLibrary.Core.Tests -c Release
cd tests/browser
npm ci
npx playwright install chromium
npm test
```

The browser tests start an isolated fixture database, run the backend checks, then use short-lived fixture cookies for simulated members. The email sign-in tests use disposable accounts. Fixture files remain under ignored `work/`; production contains no test login route.
