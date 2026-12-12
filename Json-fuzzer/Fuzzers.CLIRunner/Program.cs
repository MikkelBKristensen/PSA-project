using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using Fuzzers.Config;


namespace Fuzzers.CLIRunner;

public static class Program
{

    public static int Main(string[] args)
    {
        try
        {
            var runner = new RunnerOptions();
            var config = ArgHelper(args, runner);

            // --Matrix and --Cumulative only work on existing reports. --Coverage reruns the same arguments in an
            // instrumented copy and reports on it; otherwise just fuzz.
            if (runner.Matrix != "") return Matrix.Write(runner.Matrix);
            if (runner.Cumulative != "") return Cumulative.Write(runner);
            return runner.Coverage
                ? CoverageRunner.Run(runner)
                : FuzzLoop.Run(config, runner, args).GetAwaiter().GetResult();
        }
        // Bad arguments, or a failed step of the coverage run: the message says what went wrong.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine($"ERROR: {e.Message}");
            return 1;
        }
    }

    private static GeneratorConfig ArgHelper(string[] args, RunnerOptions runner)
    {
        // A --Weights preset is the starting point, so single weights on the command line still override it.
        var weights = Array.FindIndex(args, a => a.Equals("--Weights", StringComparison.OrdinalIgnoreCase));
        var config = WeightPresets.Create(weights >= 0 && weights + 1 < args.Length ? args[weights + 1] : "");
        var fields = typeof(GeneratorConfig).GetFields(BindingFlags.Public | BindingFlags.Instance);
        var runnerFields = typeof(RunnerOptions).GetFields(BindingFlags.Public | BindingFlags.Instance);
        string arg = string.Empty;


        for (int i = 0; i < args.Length; i++)
        {
            arg = args[i];
            var start = i;

            // Check whether next argument contains proper prefix and clean it.
            if (!arg.StartsWith("--")) throw new ArgumentException($"{arg} is not a valid argument.");
            arg = arg.Replace("--", "");

            if (_additionalArgs.Contains(arg))
            {
                HandleAdditionalArgs(arg);
                continue;
            }

            // Options for the runner itself (RunTime, Seed, Coverage, ...), matched case-insensitively.
            var runnerField = runnerFields.FirstOrDefault(f => f.Name.Equals(arg, StringComparison.OrdinalIgnoreCase));
            if (runnerField != null)
            {
                // A bool option is a flag: present means true, and it takes no value.
                if (runnerField.FieldType == typeof(bool))
                {
                    runnerField.SetValue(runner, true);
                }
                else
                {
                    SetFromNextArg(runnerField, runner, args, i, arg);
                    i++;
                }

                if (!RunnerOptions.CoverageOnly.Contains(runnerField.Name))
                    runner.ForwardedArgs.AddRange(args[start..(i + 1)]);
                continue;
            }

            // Check for valid field in config.
            if (!fields.Any(f => f.Name.Equals(arg))) throw new ArgumentException($"{arg} is not a valid argument.");

            SetFromNextArg(typeof(GeneratorConfig).GetField(arg)!, config, args, i, arg);

            // Increment i to not check the value as a new argument
            i++;
            runner.ForwardedArgs.AddRange(args[start..(i + 1)]);
        }

        return config;

    }

    // Parses args[i + 1] as the value of the field and sets it on target.
    private static void SetFromNextArg(FieldInfo field, object target, string[] args, int i, string arg)
    {
        try
        {
            // Ensure argument value is not another argument
            if (args[i + 1].StartsWith("--")) throw new ArgumentException($"Missing value for argument {arg}.");

            if (!TryParseTo(field.FieldType, args[i + 1], out var o))
            {
                throw new ArgumentException($"Invalid value: {args[i + 1]} for argument {arg}.");
            }

            // Set the parsed value to the argument field.
            field.SetValue(target, o);
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException($"Missing value for argument {arg}.");
        }
    }

    private static void HandleAdditionalArgs(string arg)
    {
        switch (arg)
        {
            case "help":
                Console.WriteLine("Sucks to suck");
                Environment.Exit(1);
                break;
            case "DefaultValues":
                var c = new GeneratorConfig();
                var fields = typeof(GeneratorConfig).GetFields();
                foreach (var field in fields)
                {
                    Console.WriteLine($"{field.Name} = {field.GetValue(c)}");
                }

                var r = new RunnerOptions();
                Console.WriteLine();
                foreach (var field in typeof(RunnerOptions).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    Console.WriteLine($"{field.Name} = {field.GetValue(r)}");
                }
                Environment.Exit(1);
                break;
        }
    }

    private static IEnumerable<string> _additionalArgs = new List<string>
    {
        // Arguments without a value. Options with a value are fields of RunnerOptions or GeneratorConfig.
        "help", "fuuuuck", "DefaultValues"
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
