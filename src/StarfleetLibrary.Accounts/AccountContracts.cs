using System.Text.Json.Serialization;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Accounts;

public sealed record AccountMember(Guid Id, string DisplayName, bool IsAdmin = false, bool IsOwner = false);
public sealed record AccountSession(string Server, string Token, long ExpiresAt, AccountMember Member)
{
    public Uri Origin()
    {
        if (!Uri.TryCreate(Server, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || Member is null || Member.Id == Guid.Empty ||
            Token is null || Token.Length != 43 || Token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            throw new InvalidDataException("The saved account session is invalid. Sign in again.");
        return uri;
    }
}
public sealed record AccountProfile(AccountMember? Member);
public sealed record SharingProfile(string FriendCode, string? PublicToken, FriendRelationship[] Relationships, string? PublicHandle = null);
public sealed record FriendRelationship(Guid Id, string DisplayName, string Status);
public sealed record FriendRequest(string FriendCode);
public sealed record PublicSharingRequest(bool Enabled);
public sealed record PublicHandleRequest(string? Handle);
public sealed record SharedCollection(string DisplayName, SharedEdition[] Editions);
public sealed record SharedEdition(Guid Id, Guid WorkId, EditionMetadata Metadata, int Count);
public sealed record NativeStartRequest(string Client, string Challenge);
public sealed record NativeStartResponse(Guid Id, string VerificationPath, int ExpiresIn);
public sealed record NativeExchangeRequest(Guid Id, string Verifier);
public sealed record NativeExchangeResponse(string Token, long ExpiresAt, AccountMember Member);
public sealed record CollectionSnapshot(CollectionCopy[] Copies, CatalogEdition[] Editions, Guid[] Withdrawn);
public sealed record CatalogPage(int Total, CatalogEdition[] Editions);
public sealed record ProposalRequest(EditionMetadata Metadata, Guid? EditionId = null, long BaseVersion = 0, Guid? WorkId = null, Guid? Supersedes = null);
public sealed record ProposalReceipt(Guid Id, Guid EditionId, ReviewState State);
public sealed record ApiProblem(string Error);
public sealed record PendingCopy(CollectionCopy Copy);
public sealed record AccountConflict(CollectionCopy Local, CollectionCopy? Remote, string Reason);
public sealed record AccountCache(string Server, Guid MemberId, CollectionSnapshot Snapshot, PendingCopy[] Pending, AccountConflict[] Conflicts, DateTimeOffset? LastSync);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(AccountSession))]
[JsonSerializable(typeof(AccountProfile))]
[JsonSerializable(typeof(SharingProfile))]
[JsonSerializable(typeof(FriendRequest))]
[JsonSerializable(typeof(PublicSharingRequest))]
[JsonSerializable(typeof(PublicHandleRequest))]
[JsonSerializable(typeof(SharedCollection))]
[JsonSerializable(typeof(NativeStartRequest))]
[JsonSerializable(typeof(NativeStartResponse))]
[JsonSerializable(typeof(NativeExchangeRequest))]
[JsonSerializable(typeof(NativeExchangeResponse))]
[JsonSerializable(typeof(CollectionSnapshot))]
[JsonSerializable(typeof(CollectionCopy))]
[JsonSerializable(typeof(CatalogPage))]
[JsonSerializable(typeof(CatalogEdition))]
[JsonSerializable(typeof(ProposalRequest))]
[JsonSerializable(typeof(ProposalReceipt))]
[JsonSerializable(typeof(CatalogProposal[]))]
[JsonSerializable(typeof(ApiProblem))]
[JsonSerializable(typeof(AccountCache))]
public partial class AccountJson : JsonSerializerContext { }
