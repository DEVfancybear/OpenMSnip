# C# 15 Extension Indexers In-Depth Reference

C# 14 introduced the `extension` block syntax to support extension methods, extension properties, and extension operators; **C# 15 further adds extension indexers in `extension` blocks**, and also enables full support for extension members with implicit `System.Index` (`^1`), `System.Range` (`1..3`), and **list patterns**.

---

## 1. Declaration syntax and supported capabilities

Indexers are inherently **instance members** only, so an `extension` block that declares an extension indexer **must provide a named receiver parameter** (`extension(T receiver)`; you can't write only the type).

```csharp
public static class SequenceIndexers
{
    extension<T>(IEnumerable<T> source)
    {
        // Read-only expression-bodied extension indexer
        public T this[int index] => source.ElementAt(index);
    }
}

IEnumerable<int> numbers = Enumerable.Range(1, 10);
int third = numbers[2]; // 3
```

### All supported indexer features
- `get` and `set` accessors (read-write, read-only, and write-only are supported)
- Expression-bodied accessors and full block-bodied accessors
- `ref`-returning and `ref readonly`-returning accessors
- Multi-parameter indexers (such as `this[int row, int col]`)
- `params` parameters, default parameters, `scoped` parameters, custom attributes
- `[IndexerName("CustomName")]` (controls the generated metadata property name, `get_CustomName`/`set_CustomName`, and `[DefaultMember("CustomName")]`)
- Works seamlessly with `?.[]` null-conditional element access, index assignment in object initializers, and list patterns

### Disallowed modifiers and syntax
- Same as other extension members: `abstract`, `virtual`, `override`, `new`, `sealed`, `partial`, `protected` (and `protected internal`/`private protected`), and `init` accessors are **disallowed**.
- There is **no** implicit or explicit `this` inside extension member bodies (use the receiver parameter name declared in `extension(...)`).
- **Type parameter inferability rule**: All type parameters declared in an `extension<T>(...)` block must appear in the combined list of the receiver parameter and the indexer parameters.

---

## 2. Implicit `Index` / `Range` and list pattern support (major interplay)

C# 15 allows extension properties (`Length` / `Count`), extension indexers (`this[int]`), and extension methods (`Slice(int, int)`, whether written the classic `this` way or in the new `extension` block) to be combined, so that **any external type** (even if the original type defines no indexing capability at all) instantly gets:
1. Forward indexing `x[0]`
2. From-end indexing `x[^1]`
3. Range slicing `x[1..3]`
4. List pattern matching `x is [10, .., 40]`

```csharp
public sealed class Readings(int[] values)
{
    public int[] Values { get; } = values;
}

public static class ReadingExtensions
{
    extension(Readings readings)
    {
        public int Count => readings.Values.Length;

        public int this[int index] => readings.Values[index];

        public Readings Slice(int start, int length)
            => new(readings.Values.AsSpan(start, length).ToArray());
    }
}

// Consumers unlock all 4 syntaxes at once:
Readings readings = new([10, 20, 30, 40]);
int first = readings[0];                     // 10
int last = readings[^1];                     // 40 (implicit Index indexing)
Readings mid = readings[1..3];               // [20, 30] (implicit Range slicing)
bool ok = readings is [10, .., 40];          // true (list patterns!)
```

> You can also mix and match: for example, if the original type already has `Count` and the extension block only adds `this[int]` and `Slice(int, int)`, it still works!

---

## 3. The precise 4-level lookup priority

When the compiler encounters an element access `receiver[args]`, it searches strictly in the following 4 steps (once an earlier step finds an applicable candidate, it stops and never falls back to a later step):

1. **Instance explicit indexers**: Indexers declared or inherited by the receiver type itself.
2. **Instance implicit indexers**: `Index`/`Range` access composed only of the receiver's own instance members (`Length`/`Count` + `this[int]` or `Slice(int, int)`).
3. **Extension explicit indexers**: Searches for applicable extension indexers following the usual extension method scope chain (current scope → outer scopes → `using` / `using static`).
4. **Extension implicit indexers**: Searches for `Length`/`Count` and `this[int]` / `Slice(int, int)` across both instance and extension members.

**Additional details**:
- **`Length` vs `Count`**: Looked up scope by scope (instance scope first, then each extension scope in turn); within the same scope, **`Length` takes precedence over `Count`**.
- **Counterintuitive case**: If type `C` itself already has `public int Length` and `public int this[int i]`, then even if you write `extension(C c) { public int this[Index i] => ...; }`, writing `c[^1]` still hits step 2 (instance implicit indexer) and does **not** call the extension `this[Index]` of step 3 (to avoid breaking backward compatibility).

---

## 4. Hard limitations and common pitfalls

| Limitation / pitfall | Behavior | Explanation and alternative |
| :--- | :--- | :--- |
| **No effect on `string` and arrays** | Even though the compiler allows declaring `extension(int[] a) { public int this[MyKey k] => ...; }`, calling `arr[key]` still reports an error | The specification explicitly excludes array access and string access (LDM 2026-04-07 decision); use an ordinary extension method or a `ReadOnlySpan<T>` wrapper / custom type instead |
| **Expression trees not supported** | `Expression<Func<IEnumerable<int>, int>> e = s => s[0];` reports a compile error | Neither extension properties nor extension indexers can be captured in an `Expression` tree; in EF Core/LINQ expressions, use explicit method calls instead |
| **`base[...]` not supported** | `base[i]` never looks up extension indexers | Consistent with extension methods |
| **Dynamic arguments bypass extension indexers** | `receiver[dynamicArg]` is bound as a dynamic element access and doesn't go through extension indexers | To call an extension indexer, first convert the argument to a static type |
| **The assigned right-hand value doesn't participate in generic inference** | In `extension<T>(int i) { public T this[int j, T t] { set { } } }`, inference fails for `i[42, null] = new object()` | Generic inference relies only on the receiver and the arguments inside the square brackets, not on the value to the right of `=`; you can disambiguate by calling the static implementation method explicitly: `E.set_Item(i, 42, null, new object())` |
| **No participation in collection spread optimization** | `int[] arr = [0, ..myReadings];` doesn't use the extension `Count`/`Length` to preallocate the array | The compiler assumes an extension count property isn't necessarily O(1), so it deliberately doesn't use it for spread preallocation |
| **Beware of overusing `this[int]` on `IEnumerable<T>`** | Writing `for (int i = 0; i < n; i++) _ = seq[i];` in a loop degrades to $O(n^2)$ if it calls `ElementAt(i)` under the hood | **Best practice**: Try to define extension indexers on types with O(1) random access (such as `IReadOnlyList<T>`, array wrapper classes, bit-field integers, matrices) or on dictionary/configuration views; don't casually attach a global O(n) indexer to the general-purpose `IEnumerable<T>` |

---

## 5. Metadata lowering, disambiguation, and XML documentation

### 5.1 Compiler-generated static implementation methods

```csharp
public static class BitExtensions
{
    extension(ref uint bits)
    {
        public bool this[int index]
        {
            get => (bits & (1u << index)) != 0;
            set
            {
                if (value) bits |= (1u << index);
                else bits &= ~(1u << index);
            }
        }
    }
}
```

The compiler generates the following on the `BitExtensions` static class:
- An extension grouping type (marked `[Extension, SpecialName, DefaultMember("Item")]`) and a marker type;
- Static implementation methods: `public static bool get_Item(ref uint bits, int index)` and `public static void set_Item(ref uint bits, int index, bool value)`.

When two imported namespaces provide conflicting extension indexers for the same type, you can call the static implementation methods directly to disambiguate:
```csharp
bool bit = BitExtensions.get_Item(ref flags, 3);
BitExtensions.set_Item(ref flags, 3, true);
```

### 5.2 XML documentation `cref` syntax

```csharp
/// <see cref="BitExtensions.extension(ref uint).this[int]"/>
/// <see cref="BitExtensions.get_Item(ref uint, int)"/>
/// <see cref="BitExtensions.set_Item(ref uint, int, bool)"/>
```

---

## 6. Recommended production usage: value-type bit indexing & `ref`-returning extension indexers

> Note: `T[]` and the multidimensional array `T[,]` are array access, so extension indexers don't apply to them; if you need multidimensional or custom indexing semantics, define them on a custom structure (such as `Grid<T>`):

```csharp
public readonly struct Grid<T>(T[] data, int width)
{
    internal readonly T[] Data = data;
    public int Width { get; } = width;
    public int Height => Data.Length / Width;
}

public static class GridExtensions
{
    extension<T>(Grid<T> grid)
    {
        // Supports ref return, so elements can be modified in place with zero copies
        public ref T this[int row, int col] => ref grid.Data[row * grid.Width + col];
    }
}

// Usage:
var grid = new Grid<int>(new int[9], 3);
grid[1, 2] = 42;
ref int cell = ref grid[1, 2];
cell += 8; // grid[1, 2] == 50
```
