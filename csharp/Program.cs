using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Data.SqlClient;

public class Program
{
    public static void Main()
    {
        string filePath = "Power2.csv"; // your file path
        string nmi = null;
        int intervalMinutes = 30; // default 30-minute intervals
        int lineCount = 0;
        int insertStatementsCnt = 0;
        string connectionString = "Server=Test;Database=test;User Id=user;Password=password;";

        var errors = new List<string>();
        if (!File.Exists(filePath))
        {
            errors.Add($"File '{filePath}' not found.");
            return;
        }

        var rawLines = new List<string>(File.ReadLines(filePath));
        var lines = new List<string>();

        // Additional function to handle weird formatted input
        string buffer = null;
        foreach (var rawLine in rawLines)
        {
            string trimmed = rawLine.TrimEnd();

            // Start new logical line if it starts with known record type
            if (trimmed.StartsWith("100") || trimmed.StartsWith("200") ||
                trimmed.StartsWith("300") || trimmed.StartsWith("400") ||
                trimmed.StartsWith("500") || trimmed.StartsWith("900"))
            {
                if (!string.IsNullOrEmpty(buffer))
                    lines.Add(buffer);

                buffer = trimmed;
            }
            else
            {
                // continuation: merge with previous line
                if (!string.IsNullOrEmpty(buffer))
                    buffer += trimmed;
                else
                    buffer = trimmed;
            }
        }
        if (!string.IsNullOrEmpty(buffer))
            lines.Add(buffer);

        //Process logical 
        try
        {
            using (var connection = new SqlConnection(connectionString))
            {
                connection.Open(); // Connecting to sql
                bool skip300 = false; // Flag to control skipping of 300 records
                for (int i = 0; i < lines.Count; i++)
                {
                    lineCount++; // to check how many line processed
                    string line = lines[i].TrimEnd();

                    var parts = line.Split(',');
                    if (parts.Length == 0)
                        continue;

                    string recordType = parts[0];

                    if (recordType == "200")
                    {
                        // Find NMI
                        if (!string.IsNullOrWhiteSpace(parts[1]))
                        {
                            if (parts[1].Length <= 10)
                            {
                                nmi = parts[1].Trim();
                            }
                            else
                            {
                                nmi = parts[1].Substring(0, 10);
                                errors.Add("Invalid length nmi : " + parts[1].Trim());
                            }
                        }
                        else
                        {
                            nmi = "NULL";
                            errors.Add("Missing nmi");
                        }
                        //}

                        // Find interval value (5, 15, 30)
                        if (int.TryParse(parts[8], out int val) && (val == 5 || val == 15 || val == 30))
                        {
                            intervalMinutes = val;
                            skip300 = false; // valid interval — process 300s
                        }
                        else
                        {
                            // Invalid interval — skip all following 300s until next 200 record
                            skip300 = true;
                            errors.Add($"Skipping 300 records for NMI {nmi} — invalid or missing interval.");
                        }

                        //}
                    }
                    else if (recordType == "300")
                    {
                        if (skip300)  // 🔧 Skip processing 300 if flag is true
                            continue;

                        // Parse date
                        string datePart = parts[1];
                        if (!DateTime.TryParseExact(datePart, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime baseDate))
                        {
                            errors.Add($"Skipping 300 record for NMI {nmi} — invalid or missing interval date.");
                            continue;
                        }
                        // Calculate how many intervals per day
                        int intervalCount = (24 * 60) / intervalMinutes;

                        // Loop only through valid data columns (starting at index 2)
                        for (int j = 0; j < intervalCount && (2 + j) < parts.Length; j++)
                        {
                            string val = parts[2 + j].Trim();
                            DateTime timestamp = baseDate.AddMinutes(j * intervalMinutes);
                            if (!double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out double consumption))
                            //    break;
                            {
                                string error = "Non-numeric data " + val + " detected on " + timestamp.ToString("yyyy-MM-dd HH:mm:ss");
                                errors.Add(error);
                            }//  note down in an error list
                            else
                            {
                                // Execute SQL directly
                                string sql = "INSERT INTO meter_readings (nmi, timestamp, consumption) VALUES (@nmi, @timestamp, @consumption)";
                                using (var cmd = new SqlCommand(sql, connection))
                                {
                                    cmd.Parameters.AddWithValue("@nmi", nmi);
                                    cmd.Parameters.AddWithValue("@timestamp", timestamp);
                                    cmd.Parameters.AddWithValue("@consumption", consumption);
                                    cmd.ExecuteNonQuery();
                                }
                                insertStatementsCnt++;
                            }
                        }
                    }
                }
            }
        }
        catch (SqlException ex)
        {
            errors.Add("SQL error occurred: " + ex.Message);
        }
        catch (Exception ex)
        {
            errors.Add("Other error occurred: " + ex.Message);
        }
        if (errors.Count == 0)
        { Console.WriteLine($"\nNo error detected."); }
        else
        {
            foreach (var err in errors)
            {
                Console.WriteLine(err);
            }
        }
        Console.WriteLine($"\nProcessed {lineCount} logical lines in total from input file.");
        Console.WriteLine($"\nGenerated {insertStatementsCnt} INSERT statements.");
    }
}
