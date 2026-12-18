using System;
using System.Globalization;
using Microsoft.Office.Interop.Excel;
using ExcelDna.Integration;

namespace Meridian.Core
{
    /// <summary>Writes a data slice to the sheet with a single array assignment (fast, one COM call for all the values).</summary>
    public static class SheetWriter
    {
        public const int MaxCells = 2000000;

        public static string Write(SliceResult r, string cube, bool newSheet)
        {
            var colDims = Math.Max(r.ColumnHeaders.Count, 1);
            var rowDims = Math.Max(r.RowDimensions.Count, r.RowHeaders.Count > 0 ? r.RowHeaders[0].Count : 1);
            var dataCols = r.ColumnHeaders.Count > 0 ? r.ColumnHeaders[0].Count : (r.Data.Count > 0 ? r.Data[0].Count : 0);
            var totalRows = colDims + r.Data.Count;
            var totalCols = rowDims + dataCols;
            if ((long)totalRows * totalCols > MaxCells)
                throw new InvalidOperationException("The grid would have " + ((long)totalRows * totalCols).ToString("N0") + " cells (limit " + MaxCells.ToString("N0") + "). Narrow the rows or columns.");

            var values = new object[totalRows, totalCols];
            for (var h = 0; h < r.ColumnHeaders.Count; h++)
                for (var c = 0; c < r.ColumnHeaders[h].Count; c++) values[h, rowDims + c] = r.ColumnHeaders[h][c];
            for (var i = 0; i < r.RowDimensions.Count && i < rowDims; i++) values[colDims - 1, i] = r.RowDimensions[i];
            for (var i = 0; i < r.Data.Count; i++)
            {
                for (var k = 0; k < r.RowHeaders[i].Count && k < rowDims; k++) values[colDims + i, k] = r.RowHeaders[i][k];
                for (var c = 0; c < r.Data[i].Count && c < dataCols; c++) values[colDims + i, rowDims + c] = ToCell(r.Data[i][c]);
            }

            var app = (Application)ExcelDnaUtil.Application;
            var prevCalc = app.Calculation;
            app.ScreenUpdating = false;
            app.Calculation = XlCalculation.xlCalculationManual;
            try
            {
                Worksheet ws;
                Range start;
                if (newSheet)
                {
                    var wb = app.ActiveWorkbook ?? app.Workbooks.Add();
                    ws = (Worksheet)wb.Worksheets.Add(After: wb.Worksheets[wb.Worksheets.Count]);
                    try { ws.Name = SafeName("Meridian " + cube, wb); } catch { }
                    start = ws.Range["A3"];
                    ws.Range["A1"].Value2 = "Meridian · " + cube + " · " + DateTime.Now.ToString("g", CultureInfo.CurrentCulture);
                    ws.Range["A1"].Font.Bold = true;
                }
                else
                {
                    ws = (Worksheet)app.ActiveSheet;
                    start = (Range)app.ActiveCell;
                }

                var target = start.Resize[totalRows, totalCols];
                target.Value2 = values;

                var head = start.Resize[colDims, totalCols];
                head.Font.Bold = true;
                head.Interior.Color = 0x4A3A2B;   // BGR: deep slate
                head.Font.Color = 0xFFFFFF;
                var rowHead = start.Offset[colDims, 0].Resize[Math.Max(r.Data.Count, 1), rowDims];
                rowHead.Font.Bold = true;
                rowHead.Interior.Color = 0xF3EEE9;
                if (r.Data.Count > 0 && dataCols > 0)
                    start.Offset[colDims, rowDims].Resize[r.Data.Count, dataCols].NumberFormat = "#,##0.00;[Red]-#,##0.00";
                target.Columns.AutoFit();
                ws.Activate();
                start.Select();
                return ws.Name + "!" + target.Address[false, false];
            }
            finally
            {
                app.Calculation = prevCalc;
                app.ScreenUpdating = true;
            }
        }

        private static object ToCell(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            if (s.Length == 0 || s.Equals("#Missing", StringComparison.OrdinalIgnoreCase)) return null;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (object)d : s;
        }

        private static string SafeName(string n, Workbook wb)
        {
            foreach (var ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) n = n.Replace(ch, '-');
            if (n.Length > 28) n = n.Substring(0, 28);
            var name = n; var i = 2;
            while (Exists(wb, name)) name = n + " " + i++;
            return name;
        }

        private static bool Exists(Workbook wb, string name)
        {
            foreach (Worksheet w in wb.Worksheets) if (string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
