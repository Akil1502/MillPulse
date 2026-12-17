using ClosedXML.Excel;
using MillPulse.Core.Floor;

namespace MillPulse.Api.Reporting;

/// <summary>Writes a shift report as an Excel workbook: a summary sheet, then one sheet per table.</summary>
public static class ShiftReportWorkbook
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const string Percent = "0.0%";
    private const string Kg = "#,##0.0";

    public static string FileName(ShiftReportDto report) =>
        $"millpulse-shift-{report.Date:yyyy-MM-dd}-{report.Shift}.xlsx";

    public static string ReasonLabel(StopCode code) => code switch
    {
        StopCode.Doffing => "Doffing",
        StopCode.CountChange => "Count change",
        StopCode.Mechanical => "Mechanical fault",
        StopCode.Electrical => "Electrical fault",
        StopCode.MaterialShortage => "Waiting for material",
        StopCode.QualityStop => "Quality stop",
        StopCode.PowerFailure => "Power failure",
        _ => "",
    };

    public static byte[] Create(ShiftReportDto report, TimeZoneInfo plantTimeZone)
    {
        using var workbook = new XLWorkbook();
        string Local(DateTimeOffset instant, string format) =>
            TimeZoneInfo.ConvertTime(instant, plantTimeZone).ToString(format, System.Globalization.CultureInfo.InvariantCulture);

        // Summary
        var summary = workbook.AddWorksheet("Summary");
        summary.Cell(1, 1).Value = $"{report.PlantName}: shift {report.Shift} report";
        summary.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        var facts = new (string Label, XLCellValue Value, string? Format)[]
        {
            ("Production date", report.Date.ToDateTime(TimeOnly.MinValue), "yyyy-mm-dd"),
            ("Shift", report.Shift, null),
            ("Period", $"{Local(report.Start, "HH:mm")}–{Local(report.End, "HH:mm")} ({plantTimeZone.Id})", null),
            ("Status", report.InProgress ? $"In progress, data until {Local(report.DataUntil, "HH:mm")}" : "Complete", null),
            ("OEE", report.Plant.Oee, Percent),
            ("Availability", report.Plant.Availability, Percent),
            ("Performance", Value(report.Plant.Performance), Percent),
            ("Quality", Value(report.Plant.Quality), Percent),
            ("Yarn produced (kg)", report.YarnKg, Kg),
            ("Waste (kg)", report.WasteKg, Kg),
            ("Planned machine hours", report.Plant.PlannedHours, Kg),
            ("Hours lost to stops", report.Plant.DowntimeLossHours, Kg),
            ("Hours lost to slow running", report.Plant.SpeedLossHours, Kg),
            ("Hours lost to waste", report.Plant.QualityLossHours, Kg),
            ("Breakdown time with a confirmed reason", Value(report.ReasonsConfirmed), Percent),
        };
        for (var i = 0; i < facts.Length; i++)
        {
            summary.Cell(i + 3, 1).Value = facts[i].Label;
            var cell = summary.Cell(i + 3, 2);
            cell.Value = facts[i].Value;
            if (facts[i].Format is { } format)
            {
                cell.Style.NumberFormat.Format = format;
            }

            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }

        summary.Column(1).Width = 40;
        summary.Column(2).Width = 34;

        AddTable(workbook, "Sections",
            ["Section", "Machine type", "Machines", "OEE", "Availability", "Performance", "Quality", "Output (kg)", "Waste (kg)"],
            [null, null, "0", Percent, Percent, Percent, Percent, Kg, Kg],
            report.Sections.Select(s => new XLCellValue[]
            {
                s.Name, s.Kind.ToString(), s.Machines, s.Oee.Oee, s.Oee.Availability, Value(s.Oee.Performance),
                Value(s.Oee.Quality), s.OutputKg, s.WasteKg,
            }));

        AddTable(workbook, "Machines",
            ["Machine", "Section", "OEE", "Availability", "Performance", "Quality", "Output (kg)", "Waste (kg)", "Breaks", "Stops", "Stopped (min)", "Main stop reason"],
            [null, null, Percent, Percent, Percent, Percent, Kg, "0.000", "0", "0", "0.0", null],
            report.Machines.Select(m => new XLCellValue[]
            {
                m.Code, m.SectionCode, m.Oee.Oee, m.Oee.Availability, Value(m.Oee.Performance), Value(m.Oee.Quality),
                m.OutputKg, m.WasteKg, m.Breaks, m.Stops, m.DowntimeMinutes, m.MainReason is { } r ? ReasonLabel(r) : "",
            }));

        AddTable(workbook, "Downtime",
            ["Reason", "Type", "Minutes", "Stops", "Reason confirmed"],
            [null, null, "#,##0.0", "0", Percent],
            report.Losses.Select(l => new XLCellValue[]
            {
                ReasonLabel(l.Reason), l.Planned ? "Planned" : "Breakdown", l.Minutes, l.Stops, Value(l.ConfirmedShare),
            }));

        AddTable(workbook, "Hours",
            ["Hour", "OEE", "Availability", "Yarn (kg)"],
            [null, Percent, Percent, Kg],
            report.Hours.Select(h => new XLCellValue[]
            {
                $"{Local(h.Start, "HH:mm")}–{Local(h.Start.AddHours(1), "HH:mm")}", Value(h.Oee), Value(h.Availability), h.YarnKg,
            }));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static XLCellValue Value(double? value) => value is { } v ? v : Blank.Value;

    private static void AddTable(
        XLWorkbook workbook, string name, string[] headers, string?[] formats, IEnumerable<XLCellValue[]> rows)
    {
        var sheet = workbook.AddWorksheet(name);
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
        }

        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                sheet.Cell(r, c + 1).Value = row[c];
            }

            r++;
        }

        var table = sheet.Range(1, 1, Math.Max(2, r - 1), headers.Length).CreateTable(name);
        table.Theme = XLTableTheme.TableStyleMedium2;
        for (var c = 0; c < headers.Length; c++)
        {
            if (formats[c] is { } format)
            {
                sheet.Column(c + 1).Style.NumberFormat.Format = format;
            }

            sheet.Column(c + 1).Width = Math.Max(12, headers[c].Length + 4);
        }

        sheet.SheetView.FreezeRows(1);
    }
}
