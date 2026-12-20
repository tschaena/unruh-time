using UnruhTime.Core.Data;
using UnruhTime.Core.Services;

namespace UnruhTime.Core;

/// <summary>Opens the database and wires up all services. Used by the CLI and the GUI.</summary>
public sealed class UnruhApp
{
    public UnruhApp(string? databasePath = null, TimeProvider? clock = null)
    {
        Clock = clock ?? TimeProvider.System;
        Database = new UnruhDatabase(databasePath ?? UnruhDatabase.DefaultPath, Clock);
        Phases = new PhaseService(Database, Clock);
        Tasks = new TaskService(Database, Clock);
        Tracking = new TrackingService(Database, Clock);
        Reports = new ReportService(Database, Clock);
        Import = new ImportService(Database, Clock);
        Settings = new SettingsService(Database);
        Slices = new SliceService(Database, Clock);
        Absence = new AbsenceService(Database, Clock, Settings);
        Log = new LogService(Database, Clock);
        Tags = new TagService(Database, Clock);
        Export = new ExportService(Reports, Tracking, Tasks, Tags, Clock);
    }

    public TimeProvider Clock { get; }
    public UnruhDatabase Database { get; }
    public PhaseService Phases { get; }
    public TaskService Tasks { get; }
    public TrackingService Tracking { get; }
    public ReportService Reports { get; }
    public ImportService Import { get; }
    public ExportService Export { get; }
    public SettingsService Settings { get; }
    public SliceService Slices { get; }
    public AbsenceService Absence { get; }
    public LogService Log { get; }
    public TagService Tags { get; }
}
