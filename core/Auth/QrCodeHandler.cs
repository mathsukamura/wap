using QRCoder;
using Wap.Crypto;
using Wap.Types;

namespace Wap.Auth;

public class QrCodeHandler
{
    private readonly AuthenticationCreds _creds;
    private readonly SocketConfig _config;
    private CancellationTokenSource? _qrCts;
    private int _qrRetryCount;

    public event Action<string>? OnQrGenerated;
    public event Action? OnQrTimeout;

    public QrCodeHandler(AuthenticationCreds creds, SocketConfig config)
    {
        _creds = creds;
        _config = config;
    }

    public string GenerateQrString(byte[] refBytes)
    {
        var noisePublic = Convert.ToBase64String(_creds.NoiseKey.Public);
        var identityPublic = Convert.ToBase64String(_creds.SignedIdentityKey.Public);
        var advSecret = Convert.ToBase64String(_creds.AdvSecretKey);
        var refStr = Convert.ToBase64String(refBytes);

        return $"{refStr},{noisePublic},{identityPublic},{advSecret}";
    }

    public void PrintQrToTerminal(string qrData)
    {
        using var qrGenerator = new QRCodeGenerator();
        var qrCodeData = qrGenerator.CreateQrCode(qrData, QRCodeGenerator.ECCLevel.L);

        var matrix = qrCodeData.ModuleMatrix;
        var size = matrix.Count;

        Console.WriteLine();
        Console.Write(new string(' ', 2));
        Console.BackgroundColor = ConsoleColor.White;
        Console.Write(new string(' ', (size + 4) * 2));
        Console.ResetColor();
        Console.WriteLine();

        for (var row = 0; row < size; row += 2)
        {
            Console.Write(new string(' ', 2));
            Console.BackgroundColor = ConsoleColor.White;
            Console.Write("    ");

            for (var col = 0; col < size; col++)
            {
                var top = matrix[row][col];
                var bottom = row + 1 < size && matrix[row + 1][col];

                Console.Write(GetBlockChar(top, bottom));
            }

            Console.BackgroundColor = ConsoleColor.White;
            Console.Write("    ");
            Console.ResetColor();
            Console.WriteLine();
        }

        Console.Write(new string(' ', 2));
        Console.BackgroundColor = ConsoleColor.White;
        Console.Write(new string(' ', (size + 4) * 2));
        Console.ResetColor();
        Console.WriteLine();
        Console.WriteLine();
    }

    public async Task StartQrRefreshLoop(Func<Task<byte[]>> fetchRef, CancellationToken ct)
    {
        _qrCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _qrRetryCount = 0;
        var maxRetries = _config.QrTimeoutMs / 20_000;

        while (!_qrCts.Token.IsCancellationRequested && _qrRetryCount < maxRetries)
        {
            var refBytes = await fetchRef();
            var qrString = GenerateQrString(refBytes);

            OnQrGenerated?.Invoke(qrString);

            if (_config.PrintQrInTerminal)
                PrintQrToTerminal(qrString);

            _qrRetryCount++;

            try
            {
                await Task.Delay(20_000, _qrCts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        OnQrTimeout?.Invoke();
    }

    public void StopQrRefresh() => _qrCts?.Cancel();

    private static string GetBlockChar(bool top, bool bottom) =>
        (top, bottom) switch
        {
            (true, true) => "\u2588",
            (true, false) => "\u2580",
            (false, true) => "\u2584",
            (false, false) => " "
        };
}
