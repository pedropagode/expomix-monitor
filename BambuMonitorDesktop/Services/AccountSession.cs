using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Views;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace BambuMonitor.Services;

public sealed record LocalAccount(string Username, bool IsAdmin, byte[] Salt, byte[] PasswordHash);

public sealed class AccountSession(JsonStoreRepository repository, LoggingService logger)
{
    private const string StoreKey = "local-accounts-v1";
    private const int Iterations = 210_000;
    private List<LocalAccount> _accounts = [];
    private int _failures;
    private DateTime _retryAt;
    [ThreadStatic] private static LocalAccount? remote;
    private LocalAccount? local;
    public LocalAccount? Current { get => remote ?? local; private set => local = value; }
    internal LocalAccount? FindRemote(string name) => _accounts.FirstOrDefault(a => a.Username.Equals(name,StringComparison.OrdinalIgnoreCase));
    internal static bool VerifyRemote(LocalAccount? account,string password) =>
        CryptographicOperations.FixedTimeEquals(Hash(password,account?.Salt ?? new byte[32]),account?.PasswordHash ?? new byte[32]) && account != null;
    internal T AsRemote<T>(LocalAccount account,Func<T> work)
    {
        if (!ReferenceEquals(account,FindRemote(account.Username))) throw new UnauthorizedAccessException();
        remote = account;
        try { return work(); } finally { remote = null; }
    }
    public bool IsAdmin => Current?.IsAdmin == true;
    public string DisplayName => Current == null ? "Entrar" : $"{Current.Username} · {(IsAdmin ? "Admin" : "Visualizador")}";
    public event Action? Changed;

    public void Initialize()
    {
        _accounts = repository.Load<List<LocalAccount>>(StoreKey, () => [], strict: true);
        if (_accounts.Count > 0) return;
        var initial = Environment.GetEnvironmentVariable("EXPOMIX_INITIAL_PASSWORD");
        if (string.IsNullOrEmpty(initial) || initial.Length < 12)
            throw new InvalidOperationException("Defina EXPOMIX_INITIAL_PASSWORD com pelo menos 12 caracteres para criar o primeiro administrador.");
        _accounts = [Create("EXPOMIX",initial,true)];
        repository.Save(StoreKey, _accounts, strict: true);
    }

    public void ReloadFromDatabase()
    {
        _accounts = repository.Load<List<LocalAccount>>(StoreKey,
            () => throw new InvalidOperationException("A base de contas não foi encontrada."), strict: true);
        Current = _accounts.FirstOrDefault(a => a.Username == Current?.Username);
        Changed?.Invoke();
    }

    private static LocalAccount Create(string username, string password, bool admin)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        return new(username, admin, salt, Hash(password, salt));
    }

    private static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);

    public bool Authenticate(string username, string password, bool adminOnly, out string error)
    {
        if (DateTime.UtcNow < _retryAt)
        {
            error = "Aguarde 15 segundos antes de tentar novamente.";
            return false;
        }

        var account = _accounts.FirstOrDefault(a => a.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
        var actual = Hash(password, account?.Salt ?? new byte[32]);
        if (account == null || !CryptographicOperations.FixedTimeEquals(actual, account.PasswordHash) ||
            (adminOnly && !account.IsAdmin))
        {
            if (++_failures >= 5) { _retryAt = DateTime.UtcNow.AddSeconds(15); _failures = 0; }
            logger.Audit("Contas", $"Tentativa de autenticação recusada. Sessão atual: {Current?.Username ?? "nenhuma"}.");
            error = adminOnly ? "Informe uma conta Admin válida." : "Usuário ou senha inválidos.";
            return false;
        }

        _failures = 0;
        Current = account;
        logger.Audit("Contas", $"{account.Username} entrou como {(account.IsAdmin ? "Admin" : "Visualizador")}.");
        Changed?.Invoke();
        error = "";
        return true;
    }

    public bool IsAdministrator(string name) =>
        _accounts.Any(a => a.Username.Equals(name, StringComparison.OrdinalIgnoreCase) && a.IsAdmin);

    public IReadOnlyList<string> Usernames => _accounts.Select(a => a.Username).Order().ToList();

    public void SaveAccount(string username, string password, bool admin, bool? editing = null)
    {
        if (!IsAdmin) throw new InvalidOperationException("Selecione uma conta Admin.");
        username = username.Trim();
        if (!Regex.IsMatch(username, @"^[\p{L}\p{N}_.-]{2,40}$"))
            throw new ArgumentException("Use de 2 a 40 letras, números, pontos, hífens ou sublinhados.");
        var previous = _accounts.FirstOrDefault(a => a.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
        if (previous != null && previous == Current && !admin)
            throw new InvalidOperationException("Use outra conta Admin para alterar o perfil desta conta.");
        if (editing == false && previous != null) throw new ArgumentException("Esse usuário já existe. Selecione a conta na lista.");
        if (editing == true && previous == null) throw new ArgumentException("A conta selecionada não existe mais.");
        var keepPassword = previous != null && password.Length == 0 && editing == true;
        if (!keepPassword && (password.Length < 8 || password.Length > 128))
            throw new ArgumentException("Use uma senha entre 8 e 128 caracteres.");
        var updated = keepPassword ? previous! with { IsAdmin = admin } : Create(previous?.Username ?? username, password, admin);
        var actor = Current!.Username;
        var next = _accounts.Where(a => a != previous).Append(updated).ToList();
        using var change = previous == null || keepPassword ? ChangeJournal.Begin($"Salvar conta {updated.Username}") : null;
        repository.Save(StoreKey, next, strict: true);
        _accounts = next;
        if (previous == Current) Current = updated;
        logger.Audit("Contas", $"{actor} {(previous == null ? "criou" : "atualizou")} {updated.Username} ({(admin ? "Admin" : "Visualizador")}).");
        Changed?.Invoke();
    }

    public void SignOut()
    {
        if (Current == null) return;
        logger.Audit("Contas", $"{Current.Username} encerrou a sessão.");
        Current = null;
        Changed?.Invoke();
    }

    public bool Prompt(bool adminOnly = false)
    {
        var dialog = new SignInWindow(this, adminOnly);
        if (Application.Current?.MainWindow is { IsVisible: true } owner) dialog.Owner = owner;
        return dialog.ShowDialog() == true;
    }

    public bool AllowAdmin(string action, bool requestSignIn = false)
    {
        if (IsAdmin) return true;
        logger.Audit("Permissões", $"{Current?.Username ?? "Sem sessão"} tentou {action}.");
        if (requestSignIn)
        {
            var choice = MessageBox.Show(
                "Esta ação de manutenção exige uma conta Admin. Entrar como Admin agora?",
                "Permissão de manutenção", MessageBoxButton.YesNo, MessageBoxImage.Question);
            return choice == MessageBoxResult.Yes && Prompt(adminOnly: true);
        }
        MessageBox.Show("Entre com uma conta Admin para realizar esta ação.", "Permissão necessária",
            MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    public void Audit(string action) =>
        logger.Audit("Operador", $"{Current?.Username ?? "Sistema"} · {action}");
}
