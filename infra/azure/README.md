# Azure deployment

The Azure deployment hosts the web app and its API on one HTTPS origin for desktop and mobile browsers. Members use the same account from Safari, a Home Screen icon or a computer. The account library stays private unless the member shares their owned books with friends or publishes a read-only link. [iPhone setup](../../docs/COMMUNITY-LIBRARY.md#signing-in-on-iphone) · [Public collection links](../../docs/COMMUNITY-LIBRARY.md#friends-and-public-collections)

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

## ISBN sources

To enable Google Books as an additional ISBN source, enable the Books API in your Google Cloud project, restrict an API key to that API, and supply it privately in the App Service setting `IsbnLookup__GoogleBooksApiKey`. Open Library, the Penguin Random House distributor catalog, and K10plus work without this setting. [Google Books API setup](https://developers.google.com/books/docs/v1/using#APIKey)

## Database and first owner

Run `dotnet tool restore`, then use `dotnet ef migrations script --idempotent --project src/StarfleetLibrary.Server` to review schema changes. From an allowed IP, sign in to Azure CLI as the database administrator. Read the deployment outputs and set the administration tool's connection string and short-lived token in the current PowerShell process.

```powershell
$outputs = az deployment group show --subscription $subscription --resource-group $group --name starfleet-community --query properties.outputs --output json | ConvertFrom-Json
$appName = $outputs.appName.value
$env:STARFLEET_SQL_CONNECTION = "Server=tcp:$($outputs.sqlServer.value),1433;Database=$($outputs.sqlDatabase.value);Encrypt=True;TrustServerCertificate=False"
$env:STARFLEET_SQL_ACCESS_TOKEN = az account get-access-token --subscription $subscription --resource 'https://database.windows.net/' --query accessToken --output tsv
dotnet run --project tools/StarfleetLibrary.Admin -- migrate
dotnet run --project tools/StarfleetLibrary.Admin -- grant-service '<app managed identity client ID>'
```

After verifying your email and signing in, use `list-members` to identify your exact member record, then `grant-owner '<member ID>'`. This requires SQL administrator access and writes an audit event. App users cannot call it through the website. Owners can manage administrator roles from Administration; personal libraries are not shown there.

## Domain and HTTPS

At the registrar, delegate your domain to the four nameservers returned by Azure DNS. Create an apex A record for the app's inbound IP, a `www` CNAME to its default hostname, and `asuid`/`asuid.www` TXT records containing its custom-domain verification ID. Use `az webapp config hostname get-external-ip` and `az webapp show` to retrieve these values from your deployment. Bind each hostname to the app, provision App Service managed certificates, and enable SNI TLS. Set `Site__Origin` to your canonical HTTPS origin. Browser visits to its `www` alias redirect there before sign-in. The web app uses the same origin for account verification, password recovery and public collection links. HTTPS also enables camera access for mobile barcode scanning.

## Email and password

**Create an account** emails a single-use link. Opening it lets the mailbox owner choose a password. **Forgot password?** emails a reset link. Resetting the password signs the account out of all browser sessions.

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

## Automatic production deployment

The **Azure community service** workflow tests the website and API on pull requests. A fork can run these checks as soon as GitHub Actions is enabled. To deploy from your fork, provision its App Service, database and HTTPS origin, then connect its `main` branch to Azure as described below. [Workflow definition](../../.github/workflows/server.yml)

### Authorize the release identity

Use PowerShell from your checkout with the Azure and GitHub CLIs signed in. The setup operator needs permission to create a user-assigned managed identity in the resource group, assign a role on the web app, and read the fork's OIDC configuration. Use a database administrator for the one-time SQL grant.

Read the fork's default OIDC subject prefix. GitHub includes immutable owner and repository IDs in newer prefixes. For an organization with a custom template, set `$subject` to the exact claim for this fork and `refs/heads/main` before creating the Azure credential. [GitHub OIDC subject formats](https://docs.github.com/en/actions/reference/security/oidc#immutable-subject-claims)

```powershell
$repo = '<your GitHub owner>/<your fork>'
$oidc = gh api "repos/$repo/actions/oidc/customization/sub" | ConvertFrom-Json
if (!$oidc.use_default -or !$oidc.sub_claim_prefix) { throw 'Review the repository OIDC subject before configuring Azure.' }
$subject = "$($oidc.sub_claim_prefix):ref:refs/heads/main"
```

Use the subscription, resource group and app name from the preceding setup. Create a dedicated release identity and grant **Website Contributor** on this App Service. Azure accepts GitHub tokens only when the issuer, audience and subject match the federated credential. [App Service deployment identity](https://learn.microsoft.com/en-us/azure/app-service/deploy-github-actions?tabs=openid)

```powershell
$appId = az webapp show --subscription $subscription --resource-group $group --name $appName --query id --output tsv
$identityName = 'starfleet-library-release'
$identity = az identity create --subscription $subscription --resource-group $group --name $identityName --output json | ConvertFrom-Json
az identity federated-credential create --subscription $subscription --resource-group $group --identity-name $identityName --name github-main --issuer 'https://token.actions.githubusercontent.com' --audiences 'api://AzureADTokenExchange' --subject $subject --output none
az role assignment create --subscription $subscription --role 'Website Contributor' --scope $appId --assignee-object-id $identity.principalId --assignee-principal-type ServicePrincipal --output none
```

Apply the initial schema as described in **Database and first owner**. With the database administrator's connection and access token still in the process environment, run the following against the application database.

```powershell
dotnet run --project tools/StarfleetLibrary.Admin -- grant-migrator $identity.clientId
```

The migrator can create tables, change objects and reference them in the `dbo` schema, and maintain EF's migration history. Review any future data backfill for additional table permissions. The web app continues to use its own managed identity. The migration job uses GitHub’s Azure-hosted single-CPU Ubuntu runner so it can connect through the template’s Azure services firewall rule. Forks with stricter SQL network rules need a migration runner with access to their database. [GitHub runner hosting](https://docs.github.com/en/actions/concepts/runners/github-hosted-runners#cloud-hosts-used-by-github-hosted-runners)

### Configure the fork

In the fork, open **Settings → Secrets and variables → Actions → Variables**. Use **New repository variable** for each setting. Each production job uses GitHub OpenID Connect (OIDC) to obtain its own short-lived Azure credentials.

| Repository variable | Value for your deployment |
| --- | --- |
| `AZURE_CLIENT_ID` | `$identity.clientId` from setup |
| `AZURE_TENANT_ID` | `$identity.tenantId` from setup |
| `AZURE_SUBSCRIPTION_ID` | Subscription containing the App Service |
| `AZURE_RESOURCE_GROUP` | Resource group containing the App Service |
| `AZURE_WEBAPP_NAME` | App Service name, available as the `appName` output of `main.bicep` |
| `AZURE_SQL_SERVER` | Fully qualified SQL server hostname from the `sqlServer` output, such as `<server>.database.windows.net` |
| `AZURE_SQL_DATABASE` | Database name from the `sqlDatabase` output |
| `PRODUCTION_URL` | Canonical HTTPS origin configured for the website, such as `https://library.example.org` |
| `DEPLOY_TO_AZURE` | Set to `true` after the release identity and destination are ready |

### Release and retry

After the checks pass on `main`, **Migrate Azure SQL** verifies the current commit and both artifact digests, then applies pending Entity Framework migrations on `ubuntu-slim`. This runner has a 15-minute job limit. Once migration succeeds, **Deploy to Azure** downloads and verifies the same web ZIP on `ubuntu-latest`, confirms the commit and deployment target, and publishes to App Service. A successful release serves the run's full commit SHA at `/release.txt` and returns `{"status":"ready"}` at `/health`, which checks database connectivity. Plan schema changes so the previous app version can keep serving during migration.

The deployment job allows 60 minutes in total. The ZIP deployment step has a 15-minute limit. After Azure accepts the ZIP, the workflow checks the live commit and database health for up to 40 minutes. Azure’s Linux startup tracker can report a timeout while a worker is still starting, so the workflow checks the site directly. The log identifies whether it is waiting for the site to respond, the new commit to serve traffic, or the database to become ready. Let this check finish before retrying a slow startup.

For the first release, or after changing repository variables, open **Actions → Azure community service → Run workflow** and choose `main`. Subsequent pushes to `main` run the workflow automatically. Pull requests and manual runs on other branches cannot deploy.

If a run fails, open the first failed step in **Actions**. An Azure sign-in failure points to the tenant, client ID, or federated subject. An Azure SQL login or permission error points to the database name, network access, or release identity's database grants. If the ZIP deployed but verification failed, compare the live `/release.txt` with the run's SHA and check `/health` and the App Service logs.

After fixing the cause, choose **Re-run failed jobs** while the commit is still at the tip of `main` and the run's artifacts are available. A deployment-only retry reuses a successful migration. Start a new run on `main` if the production target has changed. The workflow retains the artifacts for 14 days. If the run reports that its commit has been superseded, follow the current `main` run. If its artifacts have expired, choose **Run workflow** on `main` to build and deploy the current commit.

## Local development and verification

`dotnet run --project src/StarfleetLibrary.Server` uses a local SQLite development database and private local cover files. It will not contact a production database unless one is explicitly configured. Production requires Azure SQL and persistent data-protection storage. For manual registration and recovery in development, configure the email endpoint, sender address and a local Azure identity with send permission. The automated tests use an isolated in-memory mailbox.

```powershell
dotnet run --project tests/StarfleetLibrary.Server.Tests -c Release
dotnet run --project tests/StarfleetLibrary.Core.Tests -c Release
cd tests/browser
npm ci
npx playwright install chromium webkit
npm test
npx playwright test scanner sharing --browser=webkit
```

The browser tests start an isolated fixture database, run the backend checks, then use short-lived fixture cookies for simulated members. The email sign-in tests use disposable accounts. Fixture files remain under ignored `work/`; production contains no test login route.
