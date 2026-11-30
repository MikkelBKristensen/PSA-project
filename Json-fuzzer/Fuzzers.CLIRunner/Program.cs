using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Fuzzers.Config;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Fuzzers.CLIRunner;

public static class Program
{
    public static int Main(string[] args)
    {
        
        try
        {
            var config = ArgHelper(args);
            Grammar.JsonAsData.GenerateJson(config);
        }
        catch (Exception e)
        {
            
        }
        
        
        return 0;
    }

    private static GeneratorConfig ArgHelper(string[] args)
    {
        var config = new GeneratorConfig();
        var fields = typeof(GeneratorConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        string arg = string.Empty;
        
        
        for (int i = 0; i < args.Length; i++)
        {
            arg = args[i];
            
            // Check whether next argument contains proper prefix and clean it.
            if (!arg.StartsWith("--")) throw new ArgumentException($"{arg[i]} is not a valid argument.");
            arg = arg.Replace("--", "");

            if (_additionalArgs.Contains(arg))
            {
                
                // TODO: Handle additional Arguments
                continue;
            }
            
            
            // Check for valid field in config.
            if (!fields.Any(f => f.Name.Equals(arg))) throw new ArgumentException($"{arg[i]} is not a valid argument.");

            try
            {
                // Ensure argument value is not another argument
                if (args[i+1].StartsWith("--")) throw new ArgumentException($"Missing value for argument {arg}.");
                
                var property = typeof(GeneratorConfig).GetProperty(arg)!;
                if (!TryParseTo(property.PropertyType, args[i + 1], out var o))
                {
                    throw new ArgumentException($"Invalid value: {args[i + 1]} for argument {arg}.");
                }
                
                // Set the parsed value to the argument field.
                property.SetValue(config, o);
                
                
            }
            catch (IndexOutOfRangeException)
            {
                throw new ArgumentException($"Missing value for argument {arg}.");
            }
        }

        return config;

    }

    private static void HandleAdditionalArgs(string arg)
    {
        switch (arg)
        {
            case "help":
                Console.WriteLine("Sucks to suck");
                Environment.Exit(1); 
                break;
            case "default":
                var c = new GeneratorConfig();
                foreach (var prop in c.GetType().GetProperties())
                {
                    Console.WriteLine($"{prop.Name} = {prop.GetValue(c)}");
                }
                Environment.Exit(1);
                break;
        }
    }
    
    

    private static IEnumerable<string> _additionalArgs = new List<string>
    {
        "help", "fuuuuck", "default"
    };

    
    
    private static bool TryParseTo(Type type, string? input, out object? result)
    {
        result = null;

        // Nullable<T>: an empty string becomes null, otherwise parse as T
        if (Nullable.GetUnderlyingType(type) is Type inner)
        {
            if (string.IsNullOrEmpty(input)) return true;
            type = inner;
        }

        if (type == typeof(string)) { result = input; return true; }
        if (input is null) return false;
        if (type.IsEnum) return Enum.TryParse(type, input, ignoreCase: true, out result);

        // Preferred: the type's own TryParse(string, IFormatProvider, out T)
        var tryParse = type.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(string), typeof(IFormatProvider), type.MakeByRefType() }, null);
        if (tryParse != null)
        {
            var args = new object?[] { input, CultureInfo.InvariantCulture, null };
            if ((bool)tryParse.Invoke(null, args)!) { result = args[2]; return true; }
            return false;
        }

        // Fallback: TypeConverter (throws on bad input, so catch)
        var conv = TypeDescriptor.GetConverter(type);
        if (!conv.CanConvertFrom(typeof(string))) return false;
        try { result = conv.ConvertFromString(null, CultureInfo.InvariantCulture, input); return true; }
        catch { return false; }
    }

}
