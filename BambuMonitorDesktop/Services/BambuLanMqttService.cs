using System.Collections.Concurrent;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using BambuMonitor.Models;
using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Client;
using MQTTnet.Exceptions;

namespace BambuMonitor.Services;

public sealed class BambuLanMqttService : IDisposable
{
    private readonly SecretProtectionService _secrets;
    private readonly LoggingService _logger;
    private readonly ConcurrentDictionary<string, PrinterMqttSession> _sessions = new();
    // Só considera FAILED uma falha nova se esta sessão observou antes um estado ativo.
    // Isso impede que o último estado FAILED, enviado como snapshot ao iniciar, gere alerta repetido.
    private readonly ConcurrentDictionary<string, DateTime> _activeJobObserved = new();

    public event Action<PrinterModel>? TelemetryUpdated;
    public event Action<PrinterModel, string, string>? PrinterEventDetected;

    public BambuLanMqttService(SecretProtectionService secrets, LoggingService logger)
    {
        _secrets = secrets;
        _logger = logger;
    }

    public async Task StartMonitoringAsync(PrinterModel printer)
    {
        if (printer.IsDemo || !printer.IsMonitoringEnabled) return;
        if (string.IsNullOrWhiteSpace(printer.IpAddress) || string.IsNullOrWhiteSpace(printer.SerialNumber))
        {
            SetState(printer, LanConnectionState.Disconnected, "IP ou Serial não informado", PrinterStatus.Disconnected, "Aguardando configuração");
            return;
        }

        var accessCode = _secrets.Unprotect(printer.EncryptedAccessCode);
        if (string.IsNullOrWhiteSpace(accessCode))
        {
            SetState(printer, LanConnectionState.AuthRequired, "Autenticação necessária", PrinterStatus.AuthRequired, "Autenticação necessária");
            return;
        }

        await StopMonitoringAsync(printer.Id);
        // A nova sessão precisa observar um estado ativo antes de aceitar FAILED como ocorrência nova.
        _activeJobObserved.TryRemove(printer.Id, out _);

        var session = new PrinterMqttSession(printer);
        _sessions[printer.Id] = session;
        _ = Task.Run(() => RunSessionLoopAsync(session, accessCode));
    }

    public async Task StopMonitoringAsync(string printerId)
    {
        if (_sessions.TryRemove(printerId, out var session))
        {
            await session.DisposeAsync();
        }
    }

    public async Task<(LanConnectionState State, string Message, bool ReceivedTelemetry)> TestConnectionAsync(
        string ipAddress,
        string serialNumber,
        string plainOrEncryptedAccessCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ipAddress) || string.IsNullOrWhiteSpace(serialNumber))
            return (LanConnectionState.Disconnected, "Informe IP e número de série válidos.", false);

        var accessCode = plainOrEncryptedAccessCode.StartsWith("DPAPI_V1:", StringComparison.Ordinal)
            ? _secrets.Unprotect(plainOrEncryptedAccessCode)
            : plainOrEncryptedAccessCode.Trim();

        if (string.IsNullOrWhiteSpace(accessCode))
            return (LanConnectionState.AuthRequired, "Código de acesso LAN não informado.", false);

        var factory = new MqttFactory();
        using var client = factory.CreateMqttClient();
        var telemetryTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        client.ApplicationMessageReceivedAsync += e =>
        {
            if (e.ApplicationMessage.PayloadSegment.Count > 0)
                telemetryTcs.TrySetResult(true);
            return Task.CompletedTask;
        };

        try
        {
            var options = BuildMqttOptions(ipAddress.Trim(), serialNumber.Trim(), accessCode);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            var result = await client.ConnectAsync(options, timeoutCts.Token);
            if (result.ResultCode != MqttClientConnectResultCode.Success)
            {
                var authError = result.ResultCode is MqttClientConnectResultCode.BadUserNameOrPassword
                    or MqttClientConnectResultCode.NotAuthorized;
                return authError
                    ? (LanConnectionState.AuthRequired, "Autenticação recusada pela impressora. Verifique o Código de Acesso LAN.", false)
                    : (LanConnectionState.CommFailed, $"Conexão recusada ({result.ResultCode}).", false);
            }

            // Read-only subscription to device/{serial}/report
            await client.SubscribeAsync($"device/{serialNumber.Trim()}/report", MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce, timeoutCts.Token);
            await RequestFullTelemetryAsync(client, serialNumber.Trim(), timeoutCts.Token);

            var received = await Task.WhenAny(telemetryTcs.Task, Task.Delay(3500, timeoutCts.Token)) == telemetryTcs.Task;
            await client.DisconnectAsync(cancellationToken: CancellationToken.None);

            return received
                ? (LanConnectionState.Connected, "Conexão TLS/MQTT validada e telemetria recebida (somente leitura).", true)
                : (LanConnectionState.WaitingData, "Conectado via TLS/MQTT na porta 8883; aguardando pacote de telemetria da impressora.", false);
        }
        catch (MqttConnectingFailedException ex)
        {
            _logger.Warn("MQTT", $"Teste LAN falhou para {ipAddress}: {ex.ResultCode}");
            return ex.ResultCode is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized
                ? (LanConnectionState.AuthRequired, "Código de acesso rejeitado pela impressora.", false)
                : (LanConnectionState.CommFailed, $"Falha ao autenticar: {ex.ResultCode}", false);
        }
        catch (Exception ex)
        {
            _logger.Warn("MQTT", $"Teste LAN falhou para {ipAddress}: {ex.Message}");
            return (LanConnectionState.CommFailed, $"Falha de comunicação: {ex.Message}", false);
        }
    }

    private async Task RunSessionLoopAsync(PrinterMqttSession session, string accessCode)
    {
        var printer = session.Printer;
        var factory = new MqttFactory();
        int backoffSeconds = 2;

        while (!session.Cts.IsCancellationRequested)
        {
            using var client = factory.CreateMqttClient();
            client.ApplicationMessageReceivedAsync += async e =>
            {
                // Uma sessão substituída não pode atualizar o estado da sessão mais recente.
                if (!IsCurrentSession(session)) return;
                try
                {
                    var json = Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment);
                    void Apply()
                    {
                        if (!IsCurrentSession(session)) return;
                        ApplyReadOnlyTelemetry(printer, json);
                        TelemetryUpdated?.Invoke(printer);
                    }
                    var dispatcher = System.Windows.Application.Current?.Dispatcher;
                    if (dispatcher == null || dispatcher.CheckAccess()) Apply();
                    else await dispatcher.InvokeAsync(Apply);
                }
                catch (Exception ex)
                {
                    _logger.Warn("MQTT", $"Payload inválido de {printer.Name}: {ex.Message}");
                }
            };

            try
            {
                if (!IsCurrentSession(session)) break;
                SetState(printer, LanConnectionState.Connecting, "Conectando...", PrinterStatus.Connecting, "Conectando");
                var options = BuildMqttOptions(printer.IpAddress.Trim(), printer.SerialNumber.Trim(), accessCode);
                var result = await client.ConnectAsync(options, session.Cts.Token);
                if (!IsCurrentSession(session) || session.Cts.IsCancellationRequested) break;

                if (result.ResultCode != MqttClientConnectResultCode.Success)
                {
                    var isAuth = result.ResultCode is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized;
                    SetState(
                        printer,
                        isAuth ? LanConnectionState.AuthRequired : LanConnectionState.CommFailed,
                        isAuth ? "Autenticação necessária" : $"Erro MQTT ({result.ResultCode})",
                        isAuth ? PrinterStatus.AuthRequired : PrinterStatus.CommFailed,
                        isAuth ? "Autenticação necessária" : "Falha na comunicação");
                    if (isAuth) break; // Stop retrying bad credentials automatically
                }
                else
                {
                    backoffSeconds = 2;
                    // O heartbeat antigo não pode ser reutilizado para validar uma nova sessão.
                    // A partir daqui, aguardamos um pacote desta conexão; o MQTT conectado já conta como Online.
                    printer.LastCommunicationUtc = null;
                    printer.LastCommunicationDisplay = "Aguardando dados";
                    await client.SubscribeAsync($"device/{printer.SerialNumber.Trim()}/report",
                        MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce, session.Cts.Token);
                    await RequestFullTelemetryAsync(client, printer.SerialNumber.Trim(), session.Cts.Token);

                    // MQTT/TLS conectado já confirma que a impressora está online, mesmo antes do primeiro pacote.
                    // O estado operacional continua como WaitingData até chegar o gcode_state real.
                    SetState(printer, LanConnectionState.WaitingData, "Conectada · aguardando telemetria", PrinterStatus.WaitingData, "Online · aguardando dados");
                    _logger.Info("MQTT", $"Conectado em modo somente leitura a {printer.Name} ({printer.IpAddress}); solicitada telemetria inicial (pushall).");
                    PrinterEventDetected?.Invoke(printer, "Connection", "Conectado via LAN MQTT/TLS (somente leitura)");

                    bool initialTelemetryWarningLogged = false;
                    while (!session.Cts.IsCancellationRequested && client.IsConnected)
                    {
                        await Task.Delay(2000, session.Cts.Token);
                        var last = printer.LastCommunicationUtc;
                        // Se o broker aceitou a sessão MQTT/TLS, a impressora está alcançável.
                        // Ausência do primeiro payload deve manter Online · aguardando dados;
                        // não derrubar para Offline só porque a telemetria inicial demorou.
                        if (!last.HasValue && !initialTelemetryWarningLogged
                            && (DateTime.UtcNow - session.ConnectedAtUtc).TotalSeconds > 45)
                        {
                            initialTelemetryWarningLogged = true;
                            _logger.Warn("MQTT", $"{printer.Name} continua conectada via MQTT, mas ainda não enviou telemetria inicial.");
                        }
                        if (last.HasValue && (DateTime.UtcNow - last.Value).TotalSeconds > 45)
                        {
                            _logger.Warn("MQTT", $"Telemetria de {printer.Name} está desatualizada há mais de 45s; tentando reconectar.");
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (session.Cts.IsCancellationRequested || !IsCurrentSession(session)) break;
                _logger.Warn("MQTT", $"Conexão interrompida ({printer.Name}): {ex.Message}");
                var recentlySeen = printer.LastCommunicationUtc.HasValue && (DateTime.UtcNow - printer.LastCommunicationUtc.Value).TotalSeconds <= 45;
                printer.LanState = LanConnectionState.CommFailed;
                printer.LanStateLabel = recentlySeen ? "Reconectando · último pacote recente" : "Falha na comunicação";
                if (!recentlySeen)
                {
                    printer.Status = PrinterStatus.CommFailed;
                    printer.StatusLabel = "Reconectando";
                }
                printer.RefreshFormattedFields();
                PrinterEventDetected?.Invoke(printer, "Connection", $"Falha de comunicação LAN: {ex.Message}");
            }

            if (session.Cts.IsCancellationRequested) break;

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), session.Cts.Token);
                backoffSeconds = Math.Min(30, backoffSeconds * 2);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        // A sessão antiga nunca deve sobrescrever o estado de uma sessão que a substituiu.
        if (IsCurrentSession(session) && !session.Cts.IsCancellationRequested
            && printer.LanState != LanConnectionState.AuthRequired)
            SetState(printer, LanConnectionState.Disconnected, "Desconectado", PrinterStatus.Disconnected, "Desconectada");
    }

    private bool IsCurrentSession(PrinterMqttSession session)
        => _sessions.TryGetValue(session.Printer.Id, out var current) && ReferenceEquals(current, session);

    private static Task RequestFullTelemetryAsync(IMqttClient client, string serialNumber, CancellationToken cancellationToken)
    {
        // O protocolo LAN da Bambu usa pushall para solicitar o estado completo após a assinatura.
        // É uma solicitação de leitura; não inicia, pausa nem altera uma impressão.
        var payload = JsonSerializer.Serialize(new
        {
            pushing = new
            {
                sequence_id = "0",
                command = "pushall"
            }
        });

        var message = new MqttApplicationMessageBuilder()
            .WithTopic($"device/{serialNumber}/request")
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce)
            .Build();

        return client.PublishAsync(message, cancellationToken);
    }

    private static MqttClientOptions BuildMqttOptions(string ip, string serial, string accessCode)
    {
        return new MqttClientOptionsBuilder()
            .WithClientId($"BambuMonitor-{Environment.MachineName}-{serial[..Math.Min(6, serial.Length)]}")
            .WithTcpServer(ip, 8883)
            .WithCredentials("bblp", accessCode)
            .WithTlsOptions(tls =>
            {
                tls.UseTls(true);
                tls.WithAllowUntrustedCertificates(true);
                tls.WithIgnoreCertificateChainErrors(true);
                tls.WithIgnoreCertificateRevocationErrors(true);
                tls.WithCertificateValidationHandler(_ => true);
            })
            .WithTimeout(TimeSpan.FromSeconds(8))
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(20))
            .Build();
    }

    private void ApplyReadOnlyTelemetry(PrinterModel printer, string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("print", out var print))
            print = root;

        printer.LanState = LanConnectionState.Connected;
        printer.LanStateLabel = "Conectado (LAN)";
        printer.LastCommunicationUtc = DateTime.UtcNow;
        printer.LastCommunicationDisplay = DateTime.Now.ToString("HH:mm:ss");

        if (TryGetDouble(print, "nozzle_temper", out var noz)) printer.NozzleTemp = Math.Round(noz, 1);
        if (TryGetDouble(print, "nozzle_target_temper", out var nozT)) printer.NozzleTargetTemp = Math.Round(nozT, 1);
        if (TryGetDouble(print, "bed_temper", out var bed)) printer.BedTemp = Math.Round(bed, 1);
        if (TryGetDouble(print, "bed_target_temper", out var bedT)) printer.BedTargetTemp = Math.Round(bedT, 1);
        if (TryGetInt(print, "mc_percent", out var pct)) printer.ProgressPercent = Math.Clamp(pct, 0, 100);
        if (TryGetInt(print, "mc_remaining_time", out var rem)) printer.RemainingMinutes = Math.Max(0, rem);
        if (TryGetInt(print, "spd_lvl", out var spd)) printer.SpeedPercent = spd;
        if (TryGetDouble(print, "cooling_fan_speed", out var coolFan)) printer.CoolingFanPercent = NormalizeFanPercent(coolFan);
        if (TryGetDouble(print, "big_fan1_speed", out var auxFan)) printer.AuxiliaryFanPercent = NormalizeFanPercent(auxFan);
        if (TryGetDouble(print, "heatbreak_fan_speed", out var heatFan)) printer.HeatbreakFanPercent = NormalizeFanPercent(heatFan);
        if (TryGetInt(print, "layer_num", out var layer)) printer.CurrentLayer = layer;
        if (TryGetInt(print, "total_layer_num", out var totalLayers)) printer.TotalLayers = totalLayers;

        if (print.TryGetProperty("gcode_file", out var gcodeEl) && gcodeEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gcodeEl.GetString()))
            printer.CurrentGcodeFileName = gcodeEl.GetString()!;
        if (print.TryGetProperty("subtask_name", out var subEl) && subEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(subEl.GetString()))
            printer.CurrentJobName = subEl.GetString()!;
        else if (!string.IsNullOrWhiteSpace(printer.CurrentGcodeFileName))
            printer.CurrentJobName = System.IO.Path.GetFileName(printer.CurrentGcodeFileName);

        if (print.TryGetProperty("gcode_state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String)
        {
            var rawState = stateEl.GetString()?.ToUpperInvariant() ?? "";
            // A referência é criada somente quando a sessão realmente observa um trabalho ativo.
            // O pacote inicial pode conter subtask_name/progresso antigos junto de FAILED; isso não
            // significa que uma falha acabou de acontecer nesta execução do aplicativo.
            if (rawState is "RUNNING" or "PREPARE" or "PAUSE")
            {
                _activeJobObserved[printer.Id] = DateTime.UtcNow;
                printer.PendingFailedJob = false;
                printer.PendingCompletedJob = false;
            }

            // FAILED é o resultado do trabalho anterior, não um estado operacional permanente.
            // O JobRecorder registra a falha usando PendingFailedJob e a impressora permanece Ociosa.
            (printer.Status, printer.StatusLabel) = rawState switch
            {
                "RUNNING" => (PrinterStatus.Printing, "Imprimindo"),
                "PREPARE" => (PrinterStatus.Preparing, "Preparando"),
                "PAUSE" => (PrinterStatus.Paused, "Pausada"),
                "FAILED" => (PrinterStatus.Idle, "Ociosa"),
                "IDLE" or "FINISH" => (PrinterStatus.Idle, "Ociosa"),
                _ => (printer.Status is PrinterStatus.Disconnected or PrinterStatus.Connecting or PrinterStatus.WaitingData
                    ? PrinterStatus.Idle : printer.Status,
                    printer.Status is PrinterStatus.Disconnected or PrinterStatus.Connecting or PrinterStatus.WaitingData
                    ? "Ociosa" : printer.StatusLabel)
            };
            if (rawState == "FINISH")
            {
                bool completedDuringThisSession = _activeJobObserved.TryRemove(printer.Id, out var lastActive) &&
                    DateTime.UtcNow - lastActive < TimeSpan.FromMinutes(2);
                printer.PendingCompletedJob = completedDuringThisSession;
                printer.PendingFailedJob = false;
            }
            if (rawState == "FAILED")
            {
                bool failedDuringThisSession = _activeJobObserved.TryRemove(printer.Id, out var lastActive) &&
                    DateTime.UtcNow - lastActive < TimeSpan.FromMinutes(2);
                printer.PendingFailedJob = failedDuringThisSession;
                printer.PendingCompletedJob = false;
                if (failedDuringThisSession)
                    printer.LastErrorDetail = "A impressora informou falha no último trabalho.";
                else
                {
                    // Snapshot antigo recebido ao iniciar: não exibir o arquivo antigo como job atual.
                    printer.CurrentJobName = "—";
                    printer.CurrentJobPreviewPath = string.Empty;
                    printer.ProgressPercent = null;
                    printer.RemainingMinutes = null;
                    printer.ElapsedMinutes = null;
                    printer.CurrentLayer = null;
                    printer.TotalLayers = null;
                }
            }
            if (rawState is "IDLE" or "FINISH")
            {
                printer.PendingFailedJob = false;
                // O trabalho já foi arquivado pelo JobRecorder; não deixar progresso 100% preso no cartão ocioso.
                if (rawState == "IDLE" && !printer.PendingCompletedJob) printer.CurrentJobName = "—";
                printer.CurrentGcodeFileName = string.Empty;
                printer.CurrentJobPreviewPath = string.Empty;
                printer.ProgressPercent = null;
                printer.RemainingMinutes = null;
                printer.ElapsedMinutes = null;
                printer.CurrentLayer = null;
                printer.TotalLayers = null;
            }
        }
        else if (printer.Status is PrinterStatus.WaitingData or PrinterStatus.Disconnected or PrinterStatus.Connecting)
        {
            // Alguns pacotes parciais trazem temperaturas antes do estado do G-code.
            // A comunicação já confirma Online; o estado operacional ainda não foi informado.
            printer.Status = PrinterStatus.Idle;
            printer.StatusLabel = "Ociosa · estado não informado";
        }
        else if (printer.Status == PrinterStatus.Fault)
        {
            // Uma falha antiga não deve permanecer como estado atual após a impressora voltar a reportar telemetria.
            printer.Status = PrinterStatus.Idle;
            printer.StatusLabel = "Ociosa";
            printer.LastErrorDetail ??= "Falha anterior reportada pela impressora.";
        }

        // Parse AMS Lite slots only when present in telemetry
        if (print.TryGetProperty("ams", out var amsEl) && amsEl.TryGetProperty("ams", out var unitsEl) && unitsEl.ValueKind == JsonValueKind.Array)
        {
            var parsedSlots = new List<AmsSlotModel>();
            var trayNow = int.TryParse(amsEl.TryGetProperty("tray_now", out var tn) ? tn.ToString() : "-1", out var activeTray)
                ? activeTray : -1;

            foreach (var unit in unitsEl.EnumerateArray())
            {
                int.TryParse(unit.TryGetProperty("id", out var unitId) ? unitId.ToString() : "0", out var amsIndex);
                if (!unit.TryGetProperty("tray", out var traysEl) || traysEl.ValueKind != JsonValueKind.Array) continue;
                foreach (var tray in traysEl.EnumerateArray())
                {
                    int.TryParse(tray.TryGetProperty("id", out var idEl) ? idEl.ToString() : "0", out var id);
                    id += amsIndex * 4;
                    var type = tray.TryGetProperty("tray_type", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() ?? "" : "";
                    var hexRaw = tray.TryGetProperty("tray_color", out var cEl) && cEl.ValueKind == JsonValueKind.String ? cEl.GetString() ?? "" : "";
                    var hex = hexRaw.Length >= 6 ? "#" + hexRaw[..6] : "#64748B";
                    int? remPct = TryGetInt(tray, "remain", out var rVal) && rVal >= 0 ? rVal : null;

                    parsedSlots.Add(new AmsSlotModel
                    {
                        SlotIndex = id + 1,
                        Material = type,
                        ColorName = string.IsNullOrWhiteSpace(type) ? "Vazio" : type,
                        ColorHex = hex,
                        ReportedColorHex = FilamentProfiles.Hex(hexRaw),
                        RemainingPercent = remPct,
                        IsActive = id == trayNow,
                        IsAvailable = !string.IsNullOrWhiteSpace(type)
                    });

                    if (id == trayNow && !string.IsNullOrWhiteSpace(type))
                    {
                        printer.ActiveMaterial = type;
                        printer.ActiveColorHex = hex;
                    }
                }
            }
            if (parsedSlots.Count > 0)
                printer.AmsSlots = parsedSlots.Concat(printer.AmsSlots.Where(slot => slot.SlotIndex == 255)).ToList();
        }
        if (print.TryGetProperty("vt_tray", out var externalTray) && externalTray.ValueKind == JsonValueKind.Object)
        {
            var material = externalTray.TryGetProperty("tray_type", out var type) ? type.ToString() : "";
            var raw = externalTray.TryGetProperty("tray_color", out var color) ? FilamentProfiles.Hex(color.ToString()) : null;
            var active = print.TryGetProperty("ams", out var externalAms) &&
                externalAms.TryGetProperty("tray_now", out var now) && now.ToString() == "254";
            printer.AmsSlots = printer.AmsSlots.Where(slot => slot.SlotIndex != 255).Append(new AmsSlotModel
            {
                SlotIndex = 255, Material = material, ColorName = material, ReportedColorHex = raw,
                ColorHex = raw ?? "#64748B", IsAvailable = material.Length > 0, IsActive = active
            }).ToList();
        }

        printer.RecentTelemetry.Add(new TelemetryPoint
        {
            Timestamp = DateTime.Now,
            NozzleTemp = printer.NozzleTemp,
            BedTemp = printer.BedTemp,
            Progress = printer.ProgressPercent
        });
        if (printer.RecentTelemetry.Count > 120) printer.RecentTelemetry.RemoveAt(0);
        printer.RefreshFormattedFields();
    }

    private static double NormalizeFanPercent(double value) => Math.Clamp(value <= 1.0 ? value * 100.0 : value, 0, 100);

    private static bool TryGetDouble(JsonElement el, string prop, out double value)
    {
        value = 0;
        if (!el.TryGetProperty(prop, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Number) return p.TryGetDouble(out value);
        if (p.ValueKind == JsonValueKind.String) return double.TryParse(p.GetString(), System.Globalization.CultureInfo.InvariantCulture, out value);
        return false;
    }

    private static bool TryGetInt(JsonElement el, string prop, out int value)
    {
        value = 0;
        if (!el.TryGetProperty(prop, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Number) return p.TryGetInt32(out value);
        if (p.ValueKind == JsonValueKind.String) return int.TryParse(p.GetString(), out value);
        return false;
    }

    private static void SetState(PrinterModel p, LanConnectionState lanState, string lanLabel, PrinterStatus status, string statusLabel)
    {
        p.LanState = lanState;
        p.LanStateLabel = lanLabel;
        p.Status = status;
        p.StatusLabel = statusLabel;
        p.RefreshFormattedFields();
    }

    public void Dispose()
    {
        foreach (var s in _sessions.Values)
            s.Cts.Cancel();
        _sessions.Clear();
    }

    private sealed class PrinterMqttSession(PrinterModel printer) : IAsyncDisposable
    {
        public PrinterModel Printer { get; } = printer;
        public CancellationTokenSource Cts { get; } = new();
        public DateTime ConnectedAtUtc { get; } = DateTime.UtcNow;

        public ValueTask DisposeAsync()
        {
            Cts.Cancel();
            Cts.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
