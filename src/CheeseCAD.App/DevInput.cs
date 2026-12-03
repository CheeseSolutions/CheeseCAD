// SPDX-License-Identifier: LGPL-2.1-or-later
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;

namespace CheeseCAD.App;

/// <summary>
/// Dev hook (CHEESECAD_CLICKS raw steps): feeds raw pointer and key events to the window's platform
/// input callback, the way the windowing backend does, so focus, hit testing and key routing behave
/// as with real input. Built by reflection: these types aren't in Avalonia's reference assemblies.
/// </summary>
internal static class DevInput
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Assembly Base = typeof(RawInputEventArgs).Assembly;
    private static object? _mouse;
    private static int _buttons;

    private static object New(string type, params object?[] args)
    {
        var t = Base.GetType(type) ?? throw new InvalidOperationException(type);
        var ctor = t.GetConstructors(All).First(c => c.GetParameters().Length == args.Length
            && c.GetParameters().Zip(args).All(z => z.Second is null || z.First.ParameterType.IsInstanceOfType(z.Second) || z.First.ParameterType.IsEnum && z.Second is int));
        var converted = ctor.GetParameters().Zip(args).Select(z => z.First.ParameterType.IsEnum && z.Second is int n ? Enum.ToObject(z.First.ParameterType, n) : z.Second).ToArray();
        return ctor.Invoke(converted);
    }

    private static int EnumValue(string type, string name) => (int)Enum.Parse(Base.GetType(type)!, name);

    public static void Send(TopLevel top, Visual viewport, string step)
    {
        try
        {
            var impl = top.PlatformImpl!;
            var input = (Action<RawInputEventArgs>)impl.GetType().GetInterfaces().Select(i => i.GetProperty("Input", All)).First(p => p is not null)!.GetValue(impl)!;
            var root = typeof(TopLevel).GetProperties(All).Where(p => typeof(IInputRoot).IsAssignableFrom(p.PropertyType))
                .Select(p => p.GetValue(top)).OfType<IInputRoot>().FirstOrDefault() ?? (IInputRoot)top;
            var time = (ulong)Environment.TickCount64;
            if (step.StartsWith("rawkey:", StringComparison.Ordinal))
            {
                var key = (int)Enum.Parse<Key>(step[7..]);
                var keyboard = Base.GetType("Avalonia.Input.KeyboardDevice")!.GetProperty("Instance", All)!.GetValue(null);
                foreach (var kind in new[] { "KeyDown", "KeyUp" })
                {
                    input((RawInputEventArgs)New("Avalonia.Input.Raw.RawKeyEventArgs", keyboard, time++, root,
                        EnumValue("Avalonia.Input.Raw.RawKeyEventType", kind), key, 0, 0, "", 0));
                }
                return;
            }
            _mouse ??= New("Avalonia.Input.MouseDevice", New("Avalonia.Input.Pointer", Avalonia.Input.Pointer.GetNextFreeId(), PointerType.Mouse, true));
            var parts = step.Split(':');
            var xy = parts[2].Split(',');
            var at = viewport.TranslatePoint(new Point(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture)), top) ?? default;
            var left = EnumValue("Avalonia.Input.RawInputModifiers", "LeftMouseButton");
            var type = EnumValue("Avalonia.Input.Raw.RawPointerEventType", parts[1] switch { "press" => "LeftButtonDown", "release" => "LeftButtonUp", _ => "Move" });
            if (parts[1] != "move")
            {
                input((RawInputEventArgs)New("Avalonia.Input.Raw.RawPointerEventArgs", _mouse, time++, root, EnumValue("Avalonia.Input.Raw.RawPointerEventType", "Move"), at, _buttons));
            }
            _buttons = parts[1] switch { "press" => left, "release" => 0, _ => _buttons };
            input((RawInputEventArgs)New("Avalonia.Input.Raw.RawPointerEventArgs", _mouse, time, root, type, at, _buttons));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"DEVINPUT {step}: {e.GetType().Name}: {e.Message}");
        }
    }
}
