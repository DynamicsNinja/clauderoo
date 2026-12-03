// Simulate: puts an element in the state the pointer would, without a pointer. IsMouseOver and IsPressed are read-only
// and only the input system sets them, so this evaluates the element's own style and template triggers as if they were
// true and applies the winning setters as local values: the same values, from the same triggers, the real pointer
// would produce. A real hover is also over every ancestor, so Hover walks up the tree; a press is the leaf's alone. Focus
// is the same for a click into a text box (IsKeyboardFocused on it, IsKeyboardFocusWithin up the tree), without
// activating a window and so without taking the foreground from whoever is using this PC.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Binding = System.Windows.Data.Binding;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Control = System.Windows.Controls.Control;

static class Simulate
{
    /// <summary>The pointer over <paramref name="leaf"/> (and so over its ancestors); <paramref name="pressed"/>: its
    /// button held down too.</summary>
    public static void Hover(DependencyObject leaf, bool pressed = false)
    {
        for (DependencyObject? d = leaf; d != null; d = Parent(d))
            if (d is FrameworkElement fe)
                Apply(fe, pressed && ReferenceEquals(d, leaf)
                    ? new() { [UIElement.IsMouseOverProperty] = true, [ButtonBase.IsPressedProperty] = true }
                    : new() { [UIElement.IsMouseOverProperty] = true });
    }

    /// <summary>The keyboard focus in <paramref name="leaf"/>, as a click into it leaves it.</summary>
    public static void Focus(DependencyObject leaf)
    {
        for (DependencyObject? d = leaf; d != null; d = Parent(d))
            if (d is FrameworkElement fe)
                Apply(fe, ReferenceEquals(d, leaf)
                    ? new() { [UIElement.IsKeyboardFocusedProperty] = true, [UIElement.IsFocusedProperty] = true, [UIElement.IsKeyboardFocusWithinProperty] = true }
                    : new() { [UIElement.IsKeyboardFocusWithinProperty] = true });
    }

    static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    sealed record Pending(DependencyObject Target, DependencyProperty Property, object? Value, bool Simulated);

    static void Apply(FrameworkElement fe, Dictionary<DependencyProperty, bool> sims)
    {
        // Precedence as WPF has it: style triggers (base first), then template triggers; a later active trigger wins.
        var winners = new Dictionary<(DependencyObject, DependencyProperty), Pending>();
        var styles = new List<Style>();
        for (var s = fe.Style; s != null; s = s.BasedOn) styles.Insert(0, s);
        foreach (var s in styles) Run(fe, s.Triggers, null, sims, winners);
        var template = fe is Control c ? c.Template : null;
        if (template != null) Run(fe, template.Triggers, template, sims, winners);
        foreach (var p in winners.Values.Where(p => p.Simulated))
        {
            // A local value on the element itself beats any trigger: the real pointer wouldn't change it either.
            if (ReferenceEquals(p.Target, fe) && DependencyPropertyHelper.GetValueSource(fe, p.Property).BaseValueSource == BaseValueSource.Local)
                continue;
            Set(p.Target, p.Property, p.Value);
        }
    }

    static void Set(DependencyObject target, DependencyProperty prop, object? value)
    {
        switch (value)
        {
            case DynamicResourceExtension dr when target is FrameworkElement f: f.SetResourceReference(prop, dr.ResourceKey); break;
            case DynamicResourceExtension dr when target is FrameworkContentElement fc: fc.SetResourceReference(prop, dr.ResourceKey); break;
            case BindingBase b: BindingOperations.SetBinding(target, prop, b); break;
            default: target.SetValue(prop, value); break;
        }
    }

    static void Run(FrameworkElement fe, TriggerCollection triggers, FrameworkTemplate? template, Dictionary<DependencyProperty, bool> sims,
        Dictionary<(DependencyObject, DependencyProperty), Pending> winners)
    {
        foreach (var t in triggers)
        {
            var (active, simulated) = Evaluate(fe, t, template, sims);
            if (!active) continue;
            var setters = t switch
            {
                Trigger tr => tr.Setters,
                MultiTrigger mt => mt.Setters,
                DataTrigger dt => dt.Setters,
                MultiDataTrigger md => md.Setters,
                _ => null,
            };
            if (setters == null) continue;
            foreach (var s in setters.OfType<Setter>())
            {
                DependencyObject? target = s.TargetName == null ? fe : template?.FindName(s.TargetName, fe) as DependencyObject;
                if (target == null) continue;
                winners[(target, s.Property)] = new Pending(target, s.Property, s.Value, simulated);
            }
        }
    }

    static (bool Active, bool Simulated) Evaluate(FrameworkElement fe, TriggerBase t, FrameworkTemplate? template, Dictionary<DependencyProperty, bool> sims)
    {
        var conditions = t switch
        {
            Trigger tr => [(Prop(fe, tr.SourceName, tr.Property, template, sims), tr.Value)],
            MultiTrigger mt => mt.Conditions.Select(c => (Prop(fe, c.SourceName, c.Property, template, sims), c.Value)).ToList(),
            DataTrigger dt => [(Bound(fe, dt.Binding, sims), dt.Value)],
            MultiDataTrigger md => md.Conditions.Select(c => (Bound(fe, c.Binding, sims), c.Value)).ToList(),
            _ => new List<((object? Value, bool Simulated, bool Known), object)>(),
        };
        if (conditions.Count == 0) return (false, false);
        var simulated = false;
        foreach (var ((value, sim, known), wanted) in conditions)
        {
            if (!known || !Same(value, wanted)) return (false, false);
            simulated |= sim;
        }
        return (true, simulated);
    }

    static (object? Value, bool Simulated, bool Known) Prop(FrameworkElement fe, string? source, DependencyProperty? prop,
        FrameworkTemplate? template, Dictionary<DependencyProperty, bool> sims)
    {
        if (prop == null) return (null, false, false);
        var owner = source == null ? fe : template?.FindName(source, fe) as DependencyObject;
        if (owner == null) return (null, false, false);
        if (ReferenceEquals(owner, fe) && sims.TryGetValue(prop, out var v)) return (v, true, true);
        return (owner.GetValue(prop), false, true);
    }

    static (object? Value, bool Simulated, bool Known) Bound(FrameworkElement fe, BindingBase? b, Dictionary<DependencyProperty, bool> sims)
    {
        if (b is not Binding binding) return (null, false, false);
        if (binding.RelativeSource?.Mode == RelativeSourceMode.Self && binding.Path?.Path is { } path)
        {
            if (sims.FirstOrDefault(p => p.Key.Name == path) is { Key: not null } hit) return (hit.Value, true, true);
        }
        if (binding.ElementName != null || binding.RelativeSource is { Mode: not RelativeSourceMode.Self }) return (null, false, false);
        // Read the binding through a throwaway element with the same data (or the element itself, for Self).
        var copy = new Binding
        {
            Path = binding.Path, Converter = binding.Converter, ConverterParameter = binding.ConverterParameter,
            Mode = BindingMode.OneWay,
        };
        if (binding.RelativeSource?.Mode == RelativeSourceMode.Self) copy.Source = fe;
        else if (binding.Source != null) copy.Source = binding.Source;
        var probe = new FrameworkElement { DataContext = fe.DataContext };
        BindingOperations.SetBinding(probe, FrameworkElement.TagProperty, copy);
        var value = probe.Tag;
        BindingOperations.ClearBinding(probe, FrameworkElement.TagProperty);
        return (value, false, true);
    }

    static bool Same(object? actual, object? wanted)
    {
        if (Equals(actual, wanted)) return true;
        if (actual == null || wanted == null) return actual == null && (wanted == null || wanted as string == "{x:Null}");
        return string.Equals(actual.ToString(), wanted.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
