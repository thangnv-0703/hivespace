using HiveSpace.BuildingBlocks.Abstractions;
using Identity.Application.Abstractions;
using Identity.Domain;

namespace Identity.UnitTests;

/// <summary>An in-memory store with staged and committed rows, so a unit of work behaves as in the database (FEAT-039 T2).</summary>
internal sealed class FakeSeedStore : IUserRepository, IShopStore, IAuditLog, IEventOutbox
{
    private readonly List<User> _stagedUsers = [];
    private readonly List<Credential> _stagedCredentials = [];
    private readonly List<Shop> _stagedShops = [];
    private readonly List<AuditEntry> _stagedAudit = [];
    private readonly List<(string Type, object Data)> _stagedOutbox = [];

    public List<User> Users { get; } = [];

    public List<Credential> Credentials { get; } = [];

    public List<Shop> Shops { get; } = [];

    public List<AuditEntry> Audit { get; } = [];

    public List<(string Type, object Data)> Outbox { get; } = [];

    public int Saves { get; private set; }

    /// <summary>Throws this on the save that commits the next shop (a race lost at the unique index).</summary>
    public Exception? ThrowOnSave { get; set; }

    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        Task.FromResult(Users.Any(u => u.NormalizedEmail == normalizedEmail));

    public Task<User?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        Task.FromResult(Users.FirstOrDefault(u => u.NormalizedEmail == normalizedEmail));

    public void Add(User user) => _stagedUsers.Add(user);

    public void AddCredential(Credential credential) => _stagedCredentials.Add(credential);

    Task<Shop?> IShopStore.FindByIdAsync(Guid shopId, CancellationToken cancellationToken) =>
        Task.FromResult(Shops.FirstOrDefault(s => s.Id == shopId));

    public Task<Shop?> FindByOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        Task.FromResult(Shops.FirstOrDefault(s => s.OwnerUserId == ownerUserId));

    public Task<bool> NameExistsAsync(string normalizedName, CancellationToken cancellationToken) =>
        Task.FromResult(Shops.Any(s => s.NormalizedName == normalizedName));

    public void Add(Shop shop) => _stagedShops.Add(shop);

    void IAuditLog.Add(AuditEntry entry) => _stagedAudit.Add(entry);

    public void Enqueue<T>(string eventType, int version, string correlationId, T data) =>
        _stagedOutbox.Add((eventType, data!));

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (ThrowOnSave is { } exception)
        {
            ThrowOnSave = null;
            _stagedUsers.Clear();
            _stagedCredentials.Clear();
            _stagedShops.Clear();
            _stagedAudit.Clear();
            _stagedOutbox.Clear();
            throw exception;
        }

        Saves++;
        Users.AddRange(_stagedUsers);
        Credentials.AddRange(_stagedCredentials);
        Shops.AddRange(_stagedShops);
        Audit.AddRange(_stagedAudit);
        Outbox.AddRange(_stagedOutbox);
        _stagedUsers.Clear();
        _stagedCredentials.Clear();
        _stagedShops.Clear();
        _stagedAudit.Clear();
        _stagedOutbox.Clear();
        return Task.CompletedTask;
    }

    // Not used by the seed.
    public Task<User?> FindByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Credential?> FindCredentialAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<VerificationToken?> FindTokenAsync(byte[] tokenHash, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<VerificationToken>> FindPendingTokensAsync(Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void Add(User user, Credential credential, VerificationToken token) => throw new NotSupportedException();

    public Task<ExternalLogin?> FindExternalLoginAsync(string provider, string subject, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<ExternalLogin?> FindExternalLoginByUserAsync(Guid userId, string provider, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void AddExternalLogin(ExternalLogin link) => throw new NotSupportedException();

    public void RemoveCredential(Credential credential) => throw new NotSupportedException();

    public void AddToken(VerificationToken token) => throw new NotSupportedException();
}

internal sealed class FakeSeedShopReader(SeedShopFile file) : ISeedShopReader
{
    public Task<SeedShopFile> ReadAsync(string datasetPath, CancellationToken cancellationToken) => Task.FromResult(file);
}

internal sealed class FakeHasher : IPasswordHasher
{
    public string Hash(string password) => "hash-of:" + password;

    public bool Verify(string? hash, string password) => hash == Hash(password);
}

internal sealed class FakeProtector : IBankAccountProtector
{
    public EncryptedValue Protect(BankAccountNumber number, Guid shopId) => new("k1", [1, 2, 3]);

    public BankAccountNumber Unprotect(EncryptedValue value, Guid shopId) => throw new NotSupportedException();
}
