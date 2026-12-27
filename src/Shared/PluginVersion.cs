using System;
using System.Linq;

namespace MultipleInheritance.Shared;

/// <summary>Which of two versions such as 1.2.0 and 1.2.0-beta.1 is newer. The build tool and the Rider plugin share this.</summary>
internal static class PluginVersion
{
    public static bool IsNewer(string version, string than)
    {
        (int[] numbers, string[] labels) = Parse(version);
        (int[] otherNumbers, string[] otherLabels) = Parse(than);
        for (int i = 0; i < Math.Max(numbers.Length, otherNumbers.Length); i++)
        {
            int difference = numbers.ElementAtOrDefault(i).CompareTo(otherNumbers.ElementAtOrDefault(i));
            if (difference != 0)
            {
                return difference > 0;
            }
        }

        // 1.2.0 comes after 1.2.0-beta.
        if (labels.Length == 0 || otherLabels.Length == 0)
        {
            return labels.Length < otherLabels.Length;
        }

        for (int i = 0; i < Math.Min(labels.Length, otherLabels.Length); i++)
        {
            bool isNumber = long.TryParse(labels[i], out long number), isOtherNumber = long.TryParse(otherLabels[i], out long otherNumber);
            int difference = isNumber && isOtherNumber ? number.CompareTo(otherNumber)
                : isNumber != isOtherNumber ? (isNumber ? -1 : 1)
                : string.CompareOrdinal(labels[i], otherLabels[i]);
            if (difference != 0)
            {
                return difference > 0;
            }
        }

        return labels.Length > otherLabels.Length;
    }

    private static (int[] Numbers, string[] Labels) Parse(string version)
    {
        string[] parts = version.Split('+')[0].Split('-', 2);
        return (
            parts[0].Split('.').Select(n => int.TryParse(n, out int number) ? number : 0).ToArray(),
            parts.Length > 1 ? parts[1].Split('.') : []);
    }
}
