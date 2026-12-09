using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class DemoSimulationService
{
    private readonly PrinterRepository _printerRepo;
    private readonly FilamentRepository _filamentRepo;
    private readonly JobHistoryRepository _jobRepo;
    private readonly MaintenanceRepository _maintRepo;
    private readonly AlertRepository _alertRepo;
    private readonly CostCalculationService _costService;
    private readonly AlertService _alertService;
    private readonly LoggingService _logger;
    private readonly Random _rng = new();

    private static readonly (string Name, string Material, string ColorHex, int DurationMin, double Grams)[] SampleJobs =
    [
        ("Suporte_Bobina_A1.3mf", "PLA", "#22C55E", 95, 68.5),
        ("Caixa_Eletronica_v4.3mf", "PETG", "#3B82F6", 142, 112.0),
        ("Engrenagem_Planetaria.3mf", "PLA", "#F59E0B", 64, 41.2),
        ("Organizador_Gridfinity_2x3.3mf", "PLA", "#111827", 118, 88.0),
        ("Duto_Ventilacao_Bico.3mf", "PETG", "#E5E7EB", 52, 29.4),
        ("Suporte_Camera_Mesa.3mf", "TPU", "#EF4444", 78, 36.8)
    ];

    public DemoSimulationService(
        PrinterRepository printerRepo,
        FilamentRepository filamentRepo,
        JobHistoryRepository jobRepo,
        MaintenanceRepository maintRepo,
        AlertRepository alertRepo,
        CostCalculationService costService,
        AlertService alertService,
        LoggingService logger)
    {
        _printerRepo = printerRepo;
        _filamentRepo = filamentRepo;
        _jobRepo = jobRepo;
        _maintRepo = maintRepo;
        _alertRepo = alertRepo;
        _costService = costService;
        _alertService = alertService;
        _logger = logger;
    }

    public void EnsureFirstRunDemoSeed(AppSettings settings)
    {
        if (settings.DemoSeededOnce) return;
        RestoreDemoData(settings.Costs);
        settings.DemoSeededOnce = true;
    }

    public void RestoreDemoData(CostSettings costSettings)
    {
        ClearDemoData();

        var demoPrinters = new List<PrinterModel>
        {
            new()
            {
                Id = "demo-a1-01",
                Name = "A1-DEMO-01 · Bancada A",
                TagCode = "DEMO-01",
                Model = "Bambu Lab A1 + AMS Lite",
                IpAddress = "192.168.1.101 (DEMO)",
                SerialNumber = "DEMO-03919A0001",
                ConnectionType = "Simulação DEMO",
                AccentColorHex = "#22C55E",
                IsDemo = true,
                Status = PrinterStatus.Printing,
                StatusLabel = "Imprimindo",
                LanState = LanConnectionState.Connected,
                LanStateLabel = "Simulação DEMO ativa",
                CurrentJobName = "Organizador_Gridfinity_2x3.3mf",
                ProgressPercent = 64,
                NozzleTemp = 220.4,
                NozzleTargetTemp = 220,
                BedTemp = 60.1,
                BedTargetTemp = 60,
                RemainingMinutes = 41,
                ElapsedMinutes = 73,
                SpeedPercent = 100,
                ActiveMaterial = "PLA",
                ActiveColorHex = "#22C55E",
                EstimatedJobFilamentGrams = 88.0,
                IsConsumptionEstimated = true,
                CurrentLayer = 148,
                TotalLayers = 230,
                TotalPrintHours = 184.5,
                TotalCompletedJobs = 47,
                TotalFailedJobs = 2,
                LastCommunicationUtc = DateTime.UtcNow,
                LastCommunicationDisplay = "Agora (DEMO)",
                AmsSlots =
                [
                    new() { SlotIndex = 1, Material = "PLA", ColorName = "Verde", ColorHex = "#22C55E", RemainingPercent = 82, IsActive = true, IsAvailable = true },
                    new() { SlotIndex = 2, Material = "PLA", ColorName = "Preto", ColorHex = "#222222", RemainingPercent = 64, IsAvailable = true },
                    new() { SlotIndex = 3, Material = "PETG", ColorName = "Azul", ColorHex = "#2563EB", RemainingPercent = 45, IsAvailable = true },
                    new() { SlotIndex = 4, Material = "PLA", ColorName = "Branco", ColorHex = "#F1F5F9", RemainingPercent = 91, IsAvailable = true }
                ]
            },
            new()
            {
                Id = "demo-a1-02",
                Name = "A1-DEMO-02 · Bancada B",
                TagCode = "DEMO-02",
                Model = "Bambu Lab A1 + AMS Lite",
                IpAddress = "192.168.1.102 (DEMO)",
                SerialNumber = "DEMO-03919A0002",
                ConnectionType = "Simulação DEMO",
                AccentColorHex = "#3B82F6",
                IsDemo = true,
                Status = PrinterStatus.Idle,
                StatusLabel = "Ociosa",
                LanState = LanConnectionState.Connected,
                LanStateLabel = "Simulação DEMO ativa",
                CurrentJobName = "—",
                NozzleTemp = 31.2,
                NozzleTargetTemp = 0,
                BedTemp = 26.5,
                BedTargetTemp = 0,
                ActiveMaterial = "PETG",
                ActiveColorHex = "#2563EB",
                TotalPrintHours = 129.0,
                TotalCompletedJobs = 33,
                TotalFailedJobs = 1,
                LastCommunicationUtc = DateTime.UtcNow,
                LastCommunicationDisplay = "Agora (DEMO)",
                AmsSlots =
                [
                    new() { SlotIndex = 1, Material = "PETG", ColorName = "Azul", ColorHex = "#2563EB", RemainingPercent = 72, IsActive = true, IsAvailable = true },
                    new() { SlotIndex = 2, Material = "PLA", ColorName = "Cinza", ColorHex = "#64748B", RemainingPercent = 50, IsAvailable = true },
                    new() { SlotIndex = 3, Material = "PLA", ColorName = "Laranja", ColorHex = "#F97316", RemainingPercent = 18, IsAvailable = true },
                    new() { SlotIndex = 4, Material = "", ColorName = "Vazio", ColorHex = "#334155", IsAvailable = false }
                ]
            },
            new()
            {
                Id = "demo-a1-03",
                Name = "A1-DEMO-03 · Prototipagem",
                TagCode = "DEMO-03",
                Model = "Bambu Lab A1",
                IpAddress = "192.168.1.103 (DEMO)",
                SerialNumber = "DEMO-03919A0003",
                ConnectionType = "Simulação DEMO",
                AccentColorHex = "#F59E0B",
                IsDemo = true,
                Status = PrinterStatus.Paused,
                StatusLabel = "Pausada",
                LanState = LanConnectionState.Connected,
                LanStateLabel = "Simulação DEMO ativa",
                CurrentJobName = "Caixa_Eletronica_v4.3mf",
                ProgressPercent = 48,
                NozzleTemp = 215.0,
                NozzleTargetTemp = 235,
                BedTemp = 69.8,
                BedTargetTemp = 70,
                RemainingMinutes = 74,
                ElapsedMinutes = 68,
                SpeedPercent = 100,
                ActiveMaterial = "PETG",
                ActiveColorHex = "#E5E7EB",
                EstimatedJobFilamentGrams = 112.0,
                IsConsumptionEstimated = true,
                CurrentLayer = 92,
                TotalLayers = 190,
                TotalPrintHours = 212.0,
                TotalCompletedJobs = 51,
                TotalFailedJobs = 3,
                LastCommunicationUtc = DateTime.UtcNow,
                LastCommunicationDisplay = "Agora (DEMO)",
                LastErrorDetail = "Pausa manual do usuário (DEMO)"
            },
            new()
            {
                Id = "demo-a1-04",
                Name = "A1-DEMO-04 · Mini Auxiliar",
                TagCode = "DEMO-04",
                Model = "Bambu Lab A1",
                IpAddress = "192.168.1.104 (DEMO)",
                SerialNumber = "DEMO-03919A0004",
                ConnectionType = "Simulação DEMO",
                AccentColorHex = "#EF4444",
                IsDemo = true,
                Status = PrinterStatus.Printing,
                StatusLabel = "Imprimindo",
                LanState = LanConnectionState.Connected,
                LanStateLabel = "Simulação DEMO ativa",
                CurrentJobName = "Engrenagem_Planetaria.3mf",
                ProgressPercent = 27,
                NozzleTemp = 218.7,
                NozzleTargetTemp = 220,
                BedTemp = 59.9,
                BedTargetTemp = 60,
                RemainingMinutes = 46,
                ElapsedMinutes = 17,
                SpeedPercent = 124,
                ActiveMaterial = "PLA",
                ActiveColorHex = "#F59E0B",
                EstimatedJobFilamentGrams = 41.2,
                IsConsumptionEstimated = true,
                CurrentLayer = 38,
                TotalLayers = 140,
                TotalPrintHours = 94.2,
                TotalCompletedJobs = 26,
                TotalFailedJobs = 1,
                LastCommunicationUtc = DateTime.UtcNow,
                LastCommunicationDisplay = "Agora (DEMO)"
            }
        };

        foreach (var p in demoPrinters)
        {
            SeedInitialTelemetry(p);
            _printerRepo.Upsert(p);
        }

        var demoStock = new List<FilamentRollModel>
        {
            new() { Id = "demo-fil-1", Material = "PLA", ColorName = "Preto Fosco", ColorHex = "#222222", Brand = "Bambu Basic (DEMO)", InitialGramsPerRoll = 1000, RemainingGrams = 1850, RollsCount = 2, PricePerKg = 109.90, Notes = "Rolos demonstrativos", IsDemo = true },
            new() { Id = "demo-fil-2", Material = "PLA", ColorName = "Branco Gelo", ColorHex = "#EEEEEE", Brand = "Bambu Basic (DEMO)", InitialGramsPerRoll = 1000, RemainingGrams = 910, RollsCount = 1, PricePerKg = 109.90, IsDemo = true },
            new() { Id = "demo-fil-3", Material = "PLA", ColorName = "Verde Esmeralda", ColorHex = "#22C55E", Brand = "3D Lab (DEMO)", InitialGramsPerRoll = 1000, RemainingGrams = 820, RollsCount = 1, PricePerKg = 98.00, IsDemo = true },
            new() { Id = "demo-fil-4", Material = "PETG", ColorName = "Azul Cobalto", ColorHex = "#2463C7", Brand = "Voolt3D (DEMO)", InitialGramsPerRoll = 1000, RemainingGrams = 720, RollsCount = 1, PricePerKg = 122.00, IsDemo = true },
            new() { Id = "demo-fil-5", Material = "PLA", ColorName = "Laranja Alerta", ColorHex = "#F97316", Brand = "eSUN (DEMO)", InitialGramsPerRoll = 1000, RemainingGrams = 180, RollsCount = 1, PricePerKg = 115.00, LowStockThresholdGrams = 250, Notes = "Estoque baixo simulado", IsDemo = true },
            new() { Id = "demo-fil-6", Material = "TPU", ColorName = "Vermelho Rubi", ColorHex = "#DC2626", Brand = "Sainsmart (DEMO)", InitialGramsPerRoll = 500, RemainingGrams = 340, RollsCount = 1, PricePerKg = 169.00, IsDemo = true }
        };
        foreach (var f in demoStock) _filamentRepo.Upsert(f);

        // Seed 14 days of realistic demo jobs for charts & production calendar
        for (int dayOffset = 13; dayOffset >= 0; dayOffset--)
        {
            int jobsThatDay = dayOffset == 0 ? 2 : _rng.Next(1, 4);
            for (int k = 0; k < jobsThatDay; k++)
            {
                var p = demoPrinters[(dayOffset + k) % demoPrinters.Count];
                var tpl = SampleJobs[(dayOffset + k) % SampleJobs.Length];
                var start = DateTime.Today.AddDays(-dayOffset).AddHours(8 + k * 4).AddMinutes(_rng.Next(0, 40));
                var outcome = (dayOffset == 3 && k == 1) ? JobOutcome.Failed
                            : (dayOffset == 6 && k == 0) ? JobOutcome.Cancelled
                            : JobOutcome.Completed;

                var (fc, ec, oc, est) = _costService.CalculateJobCost(tpl.Grams, tpl.DurationMin, tpl.Material, p, costSettings);
                _jobRepo.Insert(new PrintJobRecord
                {
                    Id = $"demo-job-{dayOffset}-{k}",
                    PrinterId = p.Id,
                    PrinterName = p.Name,
                    JobName = tpl.Name,
                    Material = tpl.Material,
                    ColorHex = tpl.ColorHex,
                    StartedAt = start,
                    EndedAt = start.AddMinutes(tpl.DurationMin),
                    DurationMinutes = tpl.DurationMin,
                    FilamentGrams = tpl.Grams,
                    IsConsumptionEstimated = est,
                    FilamentCostBrl = fc,
                    EnergyCostBrl = ec,
                    OperationalCostBrl = oc,
                    Outcome = outcome,
                    IsDemo = true
                });
            }
        }

        // Seed maintenance tasks
        var demoMaint = new List<MaintenanceTask>
        {
            new() { Id = "demo-m1", PrinterId = "demo-a1-01", PrinterName = "A1-DEMO-01 · Bancada A", Title = "Limpeza da mesa PEI", Category = "Limpeza da mesa", IntervalDays = 7, IntervalPrintHours = 25, LastExecutedAt = DateTime.Now.AddDays(-5), LastExecutedPrintHours = 165, CurrentPrinterHours = 184.5, IsDemo = true },
            new() { Id = "demo-m2", PrinterId = "demo-a1-03", PrinterName = "A1-DEMO-03 · Prototipagem", Title = "Lubrificação dos eixos lineares", Category = "Lubrificação", IntervalDays = 30, IntervalPrintHours = 100, LastExecutedAt = DateTime.Now.AddDays(-32), LastExecutedPrintHours = 110, CurrentPrinterHours = 212.0, Notes = "Vencida no modo demonstração", IsDemo = true },
            new() { Id = "demo-m3", PrinterId = "demo-a1-02", PrinterName = "A1-DEMO-02 · Bancada B", Title = "Inspeção de correias e polias", Category = "Verificação de correias", IntervalDays = 30, IntervalPrintHours = 120, LastExecutedAt = DateTime.Now.AddDays(-10), LastExecutedPrintHours = 90, CurrentPrinterHours = 129.0, IsDemo = true },
            new() { Id = "demo-m4", PrinterId = "demo-a1-04", PrinterName = "A1-DEMO-04 · Mini Auxiliar", Title = "Limpeza do bico e extrusor", Category = "Limpeza do bico", IntervalDays = 15, IntervalPrintHours = 50, LastExecutedAt = DateTime.Now.AddDays(-13), LastExecutedPrintHours = 50, CurrentPrinterHours = 94.2, IsDemo = true }
        };
        foreach (var m in demoMaint) _maintRepo.Upsert(m);

        // Seed initial events & alerts
        _jobRepo.AddEvent(new PrinterEventRecord { PrinterId = "demo-a1-01", PrinterName = "A1-DEMO-01 · Bancada A", Timestamp = DateTime.Now.AddMinutes(-73), EventType = "PrintStart", Description = "Iniciou Organizador_Gridfinity_2x3.3mf (PLA Verde)", IsDemo = true });
        _jobRepo.AddEvent(new PrinterEventRecord { PrinterId = "demo-a1-03", PrinterName = "A1-DEMO-03 · Prototipagem", Timestamp = DateTime.Now.AddMinutes(-12), EventType = "Pause", Description = "Impressão pausada em 48%", IsDemo = true });

        _alertRepo.Insert(new AlertItem
        {
            Id = "demo-alert-1",
            Timestamp = DateTime.Now.AddMinutes(-12),
            PrinterId = "demo-a1-03",
            PrinterName = "A1-DEMO-03 · Prototipagem",
            Category = AlertCategory.PrintPaused,
            Severity = AlertSeverity.Warning,
            Description = "[DEMO] Impressão pausada há 12 min: Caixa_Eletronica_v4.3mf",
            DedupeKey = "demo-pause-03",
            IsDemo = true
        });
        _alertRepo.Insert(new AlertItem
        {
            Id = "demo-alert-2",
            Timestamp = DateTime.Now.AddMinutes(-45),
            PrinterId = "demo-fil-5",
            PrinterName = "Estoque Global",
            Category = AlertCategory.LowStock,
            Severity = AlertSeverity.Warning,
            Description = "[DEMO] Estoque baixo: PLA Laranja Alerta (180 g restantes)",
            DedupeKey = "demo-stock-5",
            IsDemo = true
        });

        _logger.Info("Demo", "Dados demonstrativos restaurados com sucesso.");
    }

    public void ClearDemoData()
    {
        _printerRepo.DeleteAllDemo();
        _filamentRepo.DeleteAllDemo();
        _jobRepo.DeleteAllDemo();
        _maintRepo.DeleteAllDemo();
        _alertRepo.DeleteAllDemo();
        _logger.Info("Demo", "Dados demonstrativos removidos.");
    }

    public List<PrinterModel> CreateSeededMemorySnapshot(CostSettings costSettings)
    {
        RestoreDemoData(costSettings);
        return _printerRepo.GetAll();
    }

    public void StepSimulation(
        IEnumerable<PrinterModel> printers,
        CostSettings costSettings,
        NotificationPreferences notifPrefs,
        Action<PrintJobRecord>? onJobCompleted = null)
    {
        foreach (var p in printers.Where(x => x.IsDemo && x.IsMonitoringEnabled))
        {
            if (p.Status == PrinterStatus.Printing)
            {
                var nextProg = Math.Min(100, (p.ProgressPercent ?? 0) + _rng.Next(1, 4));
                p.ProgressPercent = nextProg;
                p.ElapsedMinutes = (p.ElapsedMinutes ?? 0) + 1;
                p.RemainingMinutes = Math.Max(0, (p.RemainingMinutes ?? 30) - _rng.Next(1, 3));
                p.NozzleTemp = Math.Round((p.NozzleTargetTemp ?? 220) + (_rng.NextDouble() - 0.5) * 1.4, 1);
                p.BedTemp = Math.Round((p.BedTargetTemp ?? 60) + (_rng.NextDouble() - 0.5) * 0.6, 1);
                if (p.TotalLayers.HasValue && p.TotalLayers > 0)
                    p.CurrentLayer = Math.Clamp((int)(p.TotalLayers.Value * (nextProg / 100.0)), 1, p.TotalLayers.Value);

                if (nextProg >= 100)
                {
                    var finishedName = p.CurrentJobName;
                    var dur = Math.Max(15, p.ElapsedMinutes ?? 45);
                    var grams = p.EstimatedJobFilamentGrams ?? 55.0;
                    var mat = p.ActiveMaterial ?? p.DefaultMaterial;
                    var (fc, ec, oc, est) = _costService.CalculateJobCost(grams, dur, mat, p, costSettings);

                    var record = new PrintJobRecord
                    {
                        PrinterId = p.Id,
                        PrinterName = p.Name,
                        JobName = finishedName,
                        Material = mat,
                        ColorHex = p.ActiveColorHex ?? "#22C55E",
                        StartedAt = DateTime.Now.AddMinutes(-dur),
                        EndedAt = DateTime.Now,
                        DurationMinutes = dur,
                        FilamentGrams = grams,
                        IsConsumptionEstimated = est,
                        FilamentCostBrl = fc,
                        EnergyCostBrl = ec,
                        OperationalCostBrl = oc,
                        Outcome = JobOutcome.Completed,
                        IsDemo = true
                    };
                    _jobRepo.Insert(record);
                    _jobRepo.AddEvent(new PrinterEventRecord
                    {
                        PrinterId = p.Id,
                        PrinterName = p.Name,
                        Timestamp = DateTime.Now,
                        EventType = "Complete",
                        Description = $"[DEMO] Trabalho concluído: {finishedName}",
                        IsDemo = true
                    });
                    onJobCompleted?.Invoke(record);

                    p.TotalCompletedJobs++;
                    p.TotalPrintHours = Math.Round(p.TotalPrintHours + dur / 60.0, 2);
                    p.Status = PrinterStatus.Idle;
                    p.StatusLabel = "Ociosa";
                    p.CurrentJobName = "—";
                    p.ProgressPercent = null;
                    p.RemainingMinutes = null;
                    p.ElapsedMinutes = null;
                    p.NozzleTargetTemp = 0;
                    p.BedTargetTemp = 0;
                    _printerRepo.Upsert(p);

                    _alertService.TryRaiseAlert(p.Id, p.Name, AlertCategory.JobCompleted, AlertSeverity.Info,
                        $"[DEMO] Trabalho concluído: {finishedName}", notifPrefs, true, $"demo-done-{p.Id}-{DateTime.Now:HHmm}");
                }
            }
            else if (p.Status == PrinterStatus.Idle)
            {
                p.NozzleTemp = Math.Round(Math.Max(26.0, (p.NozzleTemp ?? 30) - 0.6), 1);
                p.BedTemp = Math.Round(Math.Max(24.0, (p.BedTemp ?? 26) - 0.3), 1);

                if (_rng.NextDouble() < 0.04)
                {
                    var tpl = SampleJobs[_rng.Next(SampleJobs.Length)];
                    p.Status = PrinterStatus.Printing;
                    p.StatusLabel = "Imprimindo";
                    p.CurrentJobName = tpl.Name;
                    p.ProgressPercent = 2;
                    p.ElapsedMinutes = 1;
                    p.RemainingMinutes = tpl.DurationMin;
                    p.NozzleTargetTemp = tpl.Material == "PETG" ? 240 : 220;
                    p.BedTargetTemp = tpl.Material == "PETG" ? 70 : 60;
                    p.NozzleTemp = p.NozzleTargetTemp;
                    p.BedTemp = p.BedTargetTemp;
                    p.ActiveMaterial = tpl.Material;
                    p.ActiveColorHex = tpl.ColorHex;
                    p.EstimatedJobFilamentGrams = tpl.Grams;
                    p.CurrentLayer = 3;
                    p.TotalLayers = 160;
                    _jobRepo.AddEvent(new PrinterEventRecord
                    {
                        PrinterId = p.Id,
                        PrinterName = p.Name,
                        Timestamp = DateTime.Now,
                        EventType = "PrintStart",
                        Description = $"[DEMO] Iniciou {tpl.Name}",
                        IsDemo = true
                    });
                }
            }
            else if (p.Status == PrinterStatus.Paused && _rng.NextDouble() < 0.08)
            {
                p.Status = PrinterStatus.Printing;
                p.StatusLabel = "Imprimindo";
                p.LastErrorDetail = null;
                _jobRepo.AddEvent(new PrinterEventRecord
                {
                    PrinterId = p.Id,
                    PrinterName = p.Name,
                    Timestamp = DateTime.Now,
                    EventType = "Resume",
                    Description = $"[DEMO] Impressão retomada: {p.CurrentJobName}",
                    IsDemo = true
                });
            }

            p.LastCommunicationUtc = DateTime.UtcNow;
            p.LastCommunicationDisplay = "Agora (DEMO)";
            AppendTelemetryPoint(p);
            p.RefreshFormattedFields();
        }
    }

    private static void SeedInitialTelemetry(PrinterModel p)
    {
        var baseNozzle = p.NozzleTemp ?? 30;
        var baseBed = p.BedTemp ?? 25;
        for (int i = 20; i >= 1; i--)
        {
            p.RecentTelemetry.Add(new TelemetryPoint
            {
                Timestamp = DateTime.Now.AddSeconds(-i * 6),
                NozzleTemp = Math.Round(baseNozzle + Math.Sin(i * 0.4) * 1.2, 1),
                BedTemp = Math.Round(baseBed + Math.Cos(i * 0.3) * 0.5, 1),
                Progress = p.ProgressPercent
            });
        }
    }

    public static void AppendTelemetryPoint(PrinterModel p)
    {
        p.RecentTelemetry.Add(new TelemetryPoint
        {
            Timestamp = DateTime.Now,
            NozzleTemp = p.NozzleTemp,
            BedTemp = p.BedTemp,
            Progress = p.ProgressPercent
        });
        if (p.RecentTelemetry.Count > 45)
            p.RecentTelemetry.RemoveAt(0);
    }
}
