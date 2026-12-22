# C# 15 Closed Hierarchies In-Depth Reference

C# 15 introduces the contextual keyword `closed` as a class modifier for declaring a **closed class**. The direct subclasses of a closed class can only be declared in the **same assembly and same module**, so the compiler knows the complete set of direct derived classes in every consuming assembly. This enables true **exhaustive `switch` expression checking** and stricter static validation of interface conversions.

---

## 1. Declaration syntax and core rules

```csharp
// Assembly 1
public closed record class JobStatus;
public sealed record class Queued : JobStatus;
public sealed record class Running(int PercentComplete) : JobStatus;
public sealed record class Completed(TimeSpan Elapsed) : JobStatus;
public sealed record class Failed(string Error) : JobStatus;

// Assembly 2
// public record class Paused : JobStatus; // ❌ Compile error: 'JobStatus' is a closed class
```

### Declaration rules checklist
1. **Applies only to classes (`class` / `record class`)**: `closed interface` isn't supported yet (left in the specification as a possible future extension).
2. **Implicitly `abstract`**: A `closed` class can't be instantiated directly, and you **must not** also specify the `abstract`, `sealed`, or `static` modifiers.
3. **Same assembly + same module restriction**: All direct derived classes must be in the same assembly and the same module as the `closed` base class.
4. **Not transitive (key pitfall!)**:
   - A subclass that inherits from a `closed` class is itself **not closed by default**!
   - If `Failed` isn't marked `sealed` or `closed`, an external assembly can still write `public record RetryableFailed(...) : Failed(...)`.
   - **Best practice**:
     - Always mark leaf nodes **`sealed`**.
     - If you need a multi-level closed hierarchy (such as `Expr` -> `BinaryExpr` -> `AddExpr`/`MulExpr`), the intermediate abstract layers must **also be marked `closed`**.
5. **Contextual keyword conflicts**: In C# 15, if existing code has a type or alias named `closed`, you need to escape it with `@closed` (otherwise **CS9380** or **CS1519** might be triggered).

---

## 2. Generic closed hierarchy rules

If a generic class directly inherits from a `closed` class, **every type parameter of the derived class must appear in the base class declaration**:

```csharp
public closed record class Tree<T>;

public sealed record class Leaf<T>(T Value) : Tree<T>;                       // ✅ T appears in the base class Tree<T>
public sealed record class Branch<T>(Tree<T> Left, Tree<T> Right) : Tree<T>; // ✅ T appears in the base class Tree<T>
public sealed record class ArrayLeaf<V>(V[] Values) : Tree<V[]>;             // ✅ V appears in the base class Tree<V[]>

// ❌ Compile error: type parameter U doesn't appear in the base class Tree<int>
// public sealed record class Constant<U>(U Value) : Tree<int>;
```

**Design rationale**: This rule ensures that for any closed constructed base type (such as `Tree<int>` or `Tree<string[]>`), each direct derived class has **at most one** corresponding generic instantiation, so the compiler can statically compute the complete set of possible subtypes.

---

## 3. Exhaustiveness checking rules and edge cases

### 3.1 Basic exhaustiveness and unreachable arm errors

```csharp
// Assembly 2 (cross-assembly consumption)
static string Describe(JobStatus status) => status switch
{
    Queued => "waiting",
    Running(var p) => $"{p}%",
    Completed(var elapsed) => $"done in {elapsed.TotalSeconds:F1}s",
    Failed(var err) => $"failed: {err}",
    // ✅ No CS8509 warning: all direct subclasses of JobStatus are covered
};
```

Because all the direct subclasses already exhaust the base class, if you add an arm after them that matches the base class `JobStatus`, the compiler reports an **unreachable pattern error (subsumed)**:

```csharp
_ = status switch
{
    Queued => 1,
    Running => 2,
    Completed => 3,
    Failed => 4,
    JobStatus => 5, // ❌ Compile error: the preceding arms already fully cover JobStatus
};
```

### 3.2 Nullable targets (`JobStatus?`)

When the `switch` input can be null, it's exhaustive only if it explicitly includes a `null` arm:

```csharp
static string DescribeOrUnknown(JobStatus? status) => status switch
{
    null => "unknown",
    Queued => "waiting",
    Running(var p) => $"{p}%",
    Completed(var elapsed) => $"done in {elapsed.TotalSeconds:F1}s",
    Failed(var err) => $"failed: {err}",
};
```

### 3.3 Precise subset inference for generic specializations

For `Tree<string>`, because `string` isn't an array type, there is no valid construction of `ArrayLeaf<V> : Tree<V[]>`, so the compiler **doesn't require** handling `ArrayLeaf`:

```csharp
static int CountNodes(Tree<string> tree) => tree switch
{
    Leaf<string> => 1,
    Branch<string>(var l, var r) => CountNodes(l) + CountNodes(r),
    // ✅ No need to handle ArrayLeaf<...>, because no instantiation corresponds to Tree<string>
};
```

### 3.4 Generic type parameters constrained to a `closed` class (exhaustiveness is supported!)

Unlike `union`, if a generic parameter of a method or type is constrained to a `closed` class, the compiler also performs exhaustiveness checking on it:

```csharp
public static string DescribeJob<T>(T status) where T : JobStatus => status switch
{
    Queued => "waiting",
    Running(var p) => $"{p}%",
    Completed(var elapsed) => $"done in {elapsed.TotalSeconds:F1}s",
    Failed(var err) => $"failed: {err}",
    // ✅ No warning! Adding JobStatus => ... would report an unreachable error
};
```

### 3.5 Four edge-case pitfalls (must know)

1. **Inaccessible subclasses break exhaustiveness**: If a `closed` class has `internal` or `protected` subclasses, a location that can't access those subclasses can't achieve exhaustiveness with only the visible subclasses, and must add a fallback that handles the base class (or `_`).
   - **Best practice**: Keep all direct subclasses of a `public closed` class `public` (unless you deliberately want external consumers to write a fallback arm).
2. **Non-speakable open generic subclasses**: In a generic method `M<X>(Tree<X> t)`, because `X` could in the future be `int[]`, `ArrayLeaf<V>` can't be spelled in terms of `X`, so `Leaf<X>` + `Branch<X>` can't exhaust `Tree<X>`, and a fallback arm is needed.
3. **Subclass generic constraints don't reduce the exhaustive set**: Even if `D2<U2> : C<U2> where U2 : struct` and the call site is constrained with `where X : class`, the compiler doesn't solve the constraints to eliminate `D2<X>`, and still reports that `C<X>` isn't fully covered.
4. **`closed` classes with 0 subclasses**: For a `closed` class with no declared subclasses, an empty `switch { }` still reports a non-exhaustive warning (treated as an intermediate state during development), and you need to match the base class with `C => ...`.

---

## 4. Static validation of interface conversions for sealed closed hierarchies

If a `closed` class and all its descendants are marked `sealed` or `closed` (forming a **sealed hierarchy**), the compiler enables explicit interface conversion checks similar to those for a `sealed class`:

```csharp
public closed class Shape;
public sealed class Circle : Shape;
public sealed class Square : Shape;
public interface IResizable; // Neither Shape nor any of its subclasses implements it

void Test(Shape s)
{
    // ❌ Compile error: the compiler knows that no possible runtime type of Shape can implement IResizable
    var r = (IResizable)s;
}
```
> As long as one subclass isn't marked `sealed`/`closed` (allowing external code to derive further and implement `IResizable`), this cast doesn't report a compile-time error. This is another major reason why **it's strongly recommended to always add `sealed` to leaf subclasses**!

---

## 5. Metadata and cross-language protection mechanisms

The compiler automatically generates the following metadata for a `closed` class:

```csharp
[System.Runtime.CompilerServices.IsClosedType]
public abstract class JobStatus
{
    [System.Runtime.CompilerServices.CompilerFeatureRequired("ClosedClasses")]
    protected JobStatus() { }
}
```

- **`[IsClosedType]`**: Marks the class for recognition by consuming C# 15+ compilers and by reflection/serialization tools.
- **`[CompilerFeatureRequired("ClosedClasses")]`**: Applied to all constructors to prevent older C# compilers, VB.NET, and other compilers that don't support `closed` from illegally inheriting the class externally (unlike `required`, it does **not** additionally generate `[Obsolete]`).
- If the class also has `required` members, both `[CompilerFeatureRequired("RequiredMembers")]` and `[CompilerFeatureRequired("ClosedClasses")]` are present on the constructors.

---

## 6. Automatic polymorphism inference with `System.Text.Json` in `.NET 11`

`System.Text.Json` in .NET 11 recognizes `closed` hierarchies directly, automatically discovers all derived classes (including nested `closed` hierarchies and generic specializations), and assigns deterministic `$type` discriminators, **with no need to hand-write a long list of `[JsonDerivedType]`**:

```csharp
using System.Text.Json.Serialization;

[JsonPolymorphic(InferClosedTypePolymorphism = true)]
public closed record class Shape;
public sealed record class Circle(double Radius) : Shape;
public sealed record class Square(double Length) : Shape;
```

It can be configured at three scopes:
1. **Precisely enable/disable for a single hierarchy**: `[JsonPolymorphic(InferClosedTypePolymorphism = true)]` (or set it to `false` to override the global setting).
2. **Source generator context**: `[JsonSourceGenerationOptions(InferClosedTypePolymorphism = true)]` (recommended; compatible with Native AOT and trimming).
3. **Runtime global configuration**: `new JsonSerializerOptions { InferClosedTypePolymorphism = true }` (note: when used with source generation, enabling only the runtime option without enabling it in the source generation context fails fast).

**Important rules**:
- If you also hand-write explicit `[JsonDerivedType(...)]` attributes, the explicit declarations **completely replace** (rather than append to) the inferred list (the source generator issues a warning).
- Putting `InferClosedTypePolymorphism = true` on a non-`closed` type throws `InvalidOperationException` in reflection mode and reports a compile error in source generation mode.
- .NET 11 also adds open generic derived type registration: `[JsonDerivedType(typeof(Derived<>), "derived")]`, which automatically supports direct binding, parameter reordering, partial specialization, and nested container parameters.

---

## 7. Recommended production patterns and version evolution principles

### Recommended pattern: Multi-level closed AST / state machine

```csharp
public closed record class PaymentEvent;
public sealed record class PaymentAuthorized(string AuthCode, decimal Amount) : PaymentEvent;
public sealed record class PaymentCaptured(decimal Amount) : PaymentEvent;

// The intermediate layer is also marked closed, so consumers can flatten and match all leaf nodes directly
public closed record class PaymentFailed(string Reason) : PaymentEvent;
public sealed record class CardDeclined(string Reason, string DeclineCode) : PaymentFailed(Reason);
public sealed record class GatewayTimeout(string Reason, TimeSpan Waited) : PaymentFailed(Reason);
```

### Public library evolution warnings
- **Changing an existing `public` class to `closed`** is a source/binary breaking change (it blocks external inheritance).
- **Adding a direct subclass to a published `public closed` class** causes downstream consumers that didn't write `_` to get CS8509 non-exhaustive warnings after upgrading the package (their build fails if they enable `TreatWarningsAsErrors`).
- **Conclusion**: For fully controlled hierarchies such as internal application domain models, compiler ASTs, and protocol frames, use `closed` boldly; for NuGet libraries exposed to third parties, use `closed` only for contract types that explicitly promise to be "enumeration-style closed".
