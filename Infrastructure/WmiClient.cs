using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;

namespace GameLagDoctor.Infrastructure;

/// <summary>Reads WMI through the scripting COM object, the same path 1.9.1 used.</summary>
public interface IWmiClient
{
    IReadOnlyList<IReadOnlyDictionary<string, string>> Query(string query, params string[] properties);
}

public sealed class WmiClient : IWmiClient
{
    public IReadOnlyList<IReadOnlyDictionary<string, string>> Query(string query, params string[] properties)
    {
        var rows = new List<IReadOnlyDictionary<string, string>>();
        object? locatorObject = null, serviceObject = null, setObject = null;
        try
        {
            var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is null) return rows;
            locatorObject = Activator.CreateInstance(locatorType);
            dynamic locator = locatorObject!;
            serviceObject = locator.ConnectServer(".", @"root\cimv2");
            dynamic service = serviceObject!;
            setObject = service.ExecQuery(query);
            dynamic resultSet = setObject!;
            foreach (object item in (IEnumerable)resultSet)
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                dynamic obj = item;
                foreach (var propertyName in properties)
                {
                    object? propertySetObject = null, propertyObject = null;
                    try
                    {
                        dynamic propertySet = obj.Properties_;
                        propertySetObject = propertySet;
                        dynamic property = propertySet.Item(propertyName);
                        propertyObject = property;
                        row[propertyName] = Value(property.Value);
                    }
                    catch { }
                    finally
                    {
                        Release(propertyObject);
                        Release(propertySetObject);
                    }
                }
                rows.Add(row);
                Release(item);
            }
        }
        catch { /* WMI is missing or blocked; callers treat an empty list as "not readable" */ }
        finally
        {
            Release(setObject);
            Release(serviceObject);
            Release(locatorObject);
        }
        return rows;
    }

    private static string Value(object? value)
    {
        if (value is null) return string.Empty;
        if (value is Array array) return string.Join(", ", array.Cast<object?>().Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void Release(object? value)
    {
        try
        {
            if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
        }
        catch { }
    }
}
