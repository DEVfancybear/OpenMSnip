# C# 15 Collection Expression Arguments In-Depth Reference

C# 15 extends collection expressions to allow **`with(...)` as the first element**, passing a capacity, comparer, or custom constructor arguments directly to the underlying collection's constructor or `[CollectionBuilder]` factory method.

---

## 1. Syntax and basic usage

```csharp
string[] values = ["one", "two", "three"];

// 1. Preallocate capacity for a List<T> (named arguments are supported)
List<string> names = [with(capacity: values.Length * 2), .. values];

// 2. Specify a case-insensitive comparer for a HashSet<T>
HashSet<string> unique = [with(StringComparer.OrdinalIgnoreCase), "Hello", "HELLO", "hello"];
// unique.Count == 1

// 3. Specify capacity for IList<T> / ICollection<T> (constructs List<T>(capacity) under the hood)
IList<int> buffer = [with(capacity: 128), 1, 2, 3];

// 4. Use directly in a collection initializer property
var config = new SearchConfig
{
    StopWords = [with(StringComparer.OrdinalIgnoreCase), "the", "and", "of"],
};
```

### Syntax notes
- Lexically, any collection expression element position that begins with the token sequence `with` `(` is always parsed as a `with_element`.
- **`with(...)` must be the first element of the collection expression**; appearing anywhere else is a compile error.
- An empty `[with(), ...]` is allowed (for target types that support a parameterless constructor/factory/interface, but not for arrays and `Span`).
- Arguments can be any valid expressions, with support for positional arguments, named arguments, optional parameters, and `params` expansion; **`dynamic` arguments are disallowed**.

---

## 2. Binding and lowering for three kinds of target types

### 2.1 Constructor-driven types (implement `IEnumerable` and have no `[CollectionBuilder]`)

The compiler uses standard overload resolution to find the best match among all accessible instance constructors of the target type and calls it:

```csharp
// List<T> candidate constructors: List<T>(), List<T>(int capacity), List<T>(IEnumerable<T>)
List<int> a = [with(capacity: 10), 1, 2]; // -> new List<int>(capacity: 10) + Add(1), Add(2)
List<int> b = [with([1, 2]), 3];          // -> new List<int>([1, 2]) + Add(3)
// List<int> c = [with(default)];         // ❌ Compile error: ambiguous between the int and IEnumerable<int> overloads
```

**Major capability unlocked: custom collections without a parameterless constructor are supported!**

In C# 12–14, a collection without a parameterless constructor couldn't be used with collection expressions; starting with C# 15, it can be used as long as `with(...)` satisfies any accessible constructor:

```csharp
public class NamedValues(string name) : List<int>
{
    public string Name { get; } = name;
}

// NamedValues bad = [1, 2, 3];                // ❌ Error: no parameterless constructor
NamedValues readings = [with("temperature"), 18, 21, 24]; // ✅ Valid!
```

### 2.2 `[CollectionBuilder]` factory-driven types

C# 15 allows the `Create` method that `[CollectionBuilder]` points to to have **multiple overloads**, and any configuration parameters can be declared **before** `ReadOnlySpan<T>`.

**Hard rule on parameter order**: The `ReadOnlySpan<T>` element parameter must always be **last** (this way the factory method can also be written as `params ReadOnlySpan<T>` so that ordinary code can call it directly).

```csharp
using System.Collections;
using System.Runtime.CompilerServices;

[CollectionBuilder(typeof(OrderedSetBuilder), nameof(OrderedSetBuilder.Create))]
public sealed class OrderedSet<T> : IEnumerable<T>
{
    private readonly SortedSet<T> _set;

    internal OrderedSet(ReadOnlySpan<T> items, IComparer<T>? comparer = null)
    {
        _set = new SortedSet<T>(comparer);
        foreach (var item in items) _set.Add(item);
    }

    public IEnumerator<T> GetEnumerator() => _set.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class OrderedSetBuilder
{
    // Overload 1: no extra configuration
    public static OrderedSet<T> Create<T>(params ReadOnlySpan<T> items)
        => new(items);

    // Overload 2: leading configuration parameter + trailing ReadOnlySpan<T>
    public static OrderedSet<T> Create<T>(IComparer<T>? comparer, params ReadOnlySpan<T> items)
        => new(items, comparer);
}

// Usage:
OrderedSet<string> s1 = ["b", "a"];
OrderedSet<string> s2 = [with(StringComparer.OrdinalIgnoreCase), "B", "a", "b"];
```

When performing overload resolution, the compiler removes the trailing `ReadOnlySpan<T>` from each `Create` method to form a "projection method", resolves overloads using the arguments in `with(...)`, and then calls the selected method with the `with(...)` arguments first and the element `ReadOnlySpan<T>` last:
```csharp
// Illustrative lowering
IComparer<string> _tmp1 = StringComparer.OrdinalIgnoreCase;
ReadOnlySpan<string> _tmp2 = ["B", "a", "b"];
OrderedSet<string> s2 = OrderedSetBuilder.Create<string>(_tmp1, _tmp2);
```

### 2.3 Support table for interface target types

Interface types use a set of candidate signatures curated by the compiler:

| Target interface | Allowed `with(...)` signatures | Underlying construction strategy |
| :--- | :--- | :--- |
| `IEnumerable<T>`, `IReadOnlyCollection<T>`, `IReadOnlyList<T>` | Only `()` (empty arguments) | Same as having no `with()` |
| `ICollection<T>`, `IList<T>` | `()`, `(int capacity)` | Instantiates `new List<T>()` or `new List<T>(capacity)` |

> **Unsupported target types**: Arrays (`T[]`), `Span<T>`, and `ReadOnlySpan<T>` **don't support** `with(...)`; even an empty `[with(), 1, 2]` reports a binding error.

---

## 3. Evaluation order and ref safety

### 3.1 Evaluation order details
- The arguments inside `with(...)` are each evaluated once, **left to right**, and **before** the subsequent collection element expressions.
- **Important detail (spread elements)**: For a spread element `.. GetItems()`, the timing of calling `GetItems()` to obtain the collection object strictly follows left-to-right order, but the compiler **may defer enumerating (`foreach`) that collection** until the subsequent element expressions have been evaluated. **Never rely on side effects of spread enumeration happening before subsequent elements are evaluated.**

### 3.2 Ref safety for `ref struct` collections
- If the target is a `ref struct` collection with `[CollectionBuilder]`, its `safe-context` and argument matching checks are equivalent to calling `Create(withArgs..., elementsSpan)` directly.
- If the target is a constructor-driven `ref struct` collection, its `safe-context` is the narrowest scope among `new C(withArgs...)` and all element expressions/spread expressions.

---

## 4. Four common pitfalls and how to handle them

### Pitfall 1: `with(...)` doesn't participate in outer method overload resolution (CS0121)
```csharp
static void Print(List<string> values) { }
static void Print(HashSet<string> values) { }

// ❌ CS0121 ambiguity! Although only HashSet accepts a StringComparer, outer overload resolution ignores the with(...) arguments
// Print([with(StringComparer.OrdinalIgnoreCase), "one", "ONE"]);

// ✅ Fix: declare a variable explicitly or cast to determine the target type
HashSet<string> set = [with(StringComparer.OrdinalIgnoreCase), "one", "ONE"];
Print(set);
```

### Pitfall 2: `with(...)` doesn't participate in generic type inference (CS0411)
```csharp
static void Use<T>(List<T> values) { }

// ❌ CS0411: with(10) doesn't provide a type for T, and the collection has no elements
// Use([with(10)]);

// ✅ Fix: specify the type argument explicitly
Use<int>([with(10)]);
```

### Pitfall 3: Conflict with a method named `with` (breaking change)
In C# 15, `with(...)` in the first position of a collection expression is always parsed as collection arguments rather than a method call. If existing code calls a method named `with`, escape it with `@`:
```csharp
object[] items = [@with(x, y), z]; // ✅ Calls the method named with
```

### Pitfall 4: Don't overuse an empty `with()` when no arguments are needed
Although `[with(), 1, 2]` is valid for `List<int>` / `IList<int>`, it adds no semantic value and reduces readability; use it only when passing arguments or to keep code generation templates uniform.
