---
name: csharp-15
description: >-
  Comprehensive guide, idioms, compiler rules, and migration playbook for C# 15 (.NET 11).
  Use this skill whenever writing, reviewing, refactoring, or explaining C# 15 / .NET 11 code,
  or when working with union types (`union`, `[Union]`, `IUnion`, `IUnionMembers`, `JsonUnion`),
  closed hierarchies (`closed class` / `closed record`), collection expression arguments (`[with(...)]`),
  extension indexers (`extension(...) { this[...] }`), labeled `break`/`continue` (IDE0410),
  non-virtual static interface members on down-level runtimes, the C# 15 memory safety preview
  (`unsafe(expr)`, `safe`, `updated-memory-safety-rules`), or migrating projects from C# 14 to C# 15.
---

# Modern Development and Best Practices Guide for C# 15 (.NET 11)

This skill is compiled from the official Microsoft Learn documentation, the `dotnet/csharplang` (`proposals/csharp-15.0/`) specifications, and the `dotnet/roslyn` (.NET 11 SDK) compiler implementation. It provides precise syntax rules, architectural choices, pitfall guidance, and idiomatic patterns for writing, refactoring, and reviewing C# 15 code.

> **Environment baseline**: In the .NET 11 SDK (Visual Studio 2026), projects that target `net11.0` use **C# 15** by default. Only the updated memory safety model is a preview feature, which requires you to explicitly set `<LangVersion>preview</LangVersion>` (and the optional feature flag `updated-memory-safety-rules`).

---

## 1. Overview of new C# 15 features

| Feature | Status | Core syntax / mechanism | When to use | In-depth reference |
| :--- | :--- | :--- | :--- | :--- |
| **Union types** | GA | `public union Pet(Cat, Dog, Bird);`, `[Union]`, `IUnion`, `IUnionMembers` | Combine a closed set of types that don't inherit from each other (Result/Option/polymorphic payloads) and get exhaustive pattern matching and implicit conversions | [union-types.md](./references/union-types.md) |
| **Closed hierarchies** | GA | `public closed record class GateState;` | Restrict direct inheritance of a class to its declaring assembly, so that consumers' `switch` expressions are naturally exhaustive | [closed-hierarchies.md](./references/closed-hierarchies.md) |
| **Collection expression arguments** | GA | `[with(capacity: 32), ..items]`, `[with(comparer), "a", "b"]` | Pass a capacity, comparer, or required constructor arguments to a collection constructor or `[CollectionBuilder]` factory | [collection-expression-arguments.md](./references/collection-expression-arguments.md) |
| **Extension indexers** | GA | `extension(T x) { public R this[int i] => ...; }` | Add `[]`, `^1`, `1..3` slicing, and list pattern support to external types | [extension-indexers.md](./references/extension-indexers.md) |
| **Labeled `break` / `continue`** | GA | `outer: for (...) { break outer; continue outer; }` | Replace boolean flags and `goto` in deeply nested loops (with analyzer rule `IDE0410`) | [labeled-break-continue.md](./references/labeled-break-continue.md) |
| **Non-virtual static interface members on older runtimes** | GA | `interface I { public static T Helper() => ...; }` | Use static interface helper members on older runtimes without default interface implementation (DIM) support (such as .NET Framework / .NET Standard 2.0) | [static-interface-members.md](./references/static-interface-members.md) |
| **Updated memory safety model** | Preview | `unsafe(expr)`, `safe` modifier, `updated-memory-safety-rules` | Narrow `unsafe` precisely to the points that access unmanaged memory, and propagate auditable safety contracts to callers | [memory-safety-preview.md](./references/memory-safety-preview.md) |
| **Breaking changes and migration** | GA | `@with`, `@union`, `@closed`, narrowed safe context for `Span<T>` | Troubleshoot compile errors and migrate when upgrading from C# 14 / .NET 10 to C# 15 / .NET 11 | [breaking-changes-migration.md](./references/breaking-changes-migration.md) |

---

## 2. Architectural decision guide

### 2.1 `union` vs `closed class` vs ordinary `interface`

When you need to express "a value can only be one of a limited number of cases", use the following matrix to choose a technique:

| Dimension | `union` (union type) | `closed class` / `closed record` (closed hierarchy) | Ordinary `interface` / `abstract class` |
| :--- | :--- | :--- | :--- |
| **Inheritance relationship required between members** | **Not required** (can combine any existing types, including `int`, `string`, third-party classes, and interfaces) | **Required** (all direct subclasses must inherit from the `closed` base class) | Inheritance/implementation required |
| **Default underlying form** | Generates a value type `struct` (single `object?` field; value-type cases are boxed; you can hand-write a non-boxing custom union) | Reference type `class` / `record class` (implicitly `abstract`) | Reference type or interface |
| **Implicit conversions** | **Supported** (each case type converts implicitly to the union and to `Union?`) | Standard upcast from subclass | Standard upcast from implementation |
| **`switch` exhaustiveness checking** | **Supported** (no warning when all case types are covered) | **Supported** (no warning when all direct subclasses in the current assembly are covered; supports `where T : ClosedBase`) | Not supported (`_` is required) |
| **Cross-assembly extension** | Not extensible (the case list is fixed at the declaration) | Direct subclasses can't cross assemblies; **subclasses that aren't `closed`/`sealed` can still be inherited externally** | Freely extensible |
| **Default zero-value risk** | The `Value` of `default(MyUnion)` is `null` (can trigger `SwitchExpressionException`) | Reference types follow standard nullable analysis (a non-nullable reference is never implicitly `null`) | Follows nullable analysis |
| **`.NET 11 System.Text.Json`** | Serializes the active inner value directly (no `$type` wrapper); when cases are all objects, use `[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]` | Use `[JsonPolymorphic(InferClosedTypePolymorphism = true)]` to automatically infer derived classes and discriminators | All `[JsonDerivedType]` attributes must be written by hand |

**Rules of thumb**:
- Need to combine **existing/unrelated types**, or build `Result<T, E>` / `OneOrMore<T>` / bare-value JSON polymorphism → choose **`union`**.
- Need a **domain algebraic data type (ADT)**, shared base-class state/behavior, `record` value equality and deconstruction, or polymorphic JSON with a `$type` discriminator → choose **`closed record class`** (and mark leaf types `sealed`).
- Need **open-ended plugin extensibility** → keep an ordinary **`interface`** or a non-closed **`abstract class`**.

### 2.2 Choosing collection expression `with(...)`

- Capacity is known, or you want to skip repeated resizing (such as `List<T>`, `IList<T>`, `ICollection<T>`) → `[with(capacity: n), ..source]`.
- A custom comparer is needed (`HashSet<T>`, `Dictionary<K, V>`, `SortedSet<T>`, `FrozenSet<T>`, and so on) → `[with(StringComparer.OrdinalIgnoreCase), "a", "A"]`.
- The collection type **has no parameterless constructor** (a context/name/configuration must be passed) → starting with C# 15, you can use `[with(requiredArg), e1, e2]` directly.
- Custom `[CollectionBuilder]` type → put configuration parameters **before** `ReadOnlySpan<T>`, which allows both direct `params ReadOnlySpan<T>` calls and `[with(...), ...]`.

### 2.3 Choosing control flow for nested loops

- Only breaking out of or skipping the outer loop across 2–3 loop levels, with cohesive logic → prefer **labeled `break label;` / `continue label;`** (and enable `IDE0410`).
- The nested logic is complex, needs to return a computed result, or needs to be tested independently → prefer **extracting a local function or private method** and using `return` directly.
- Don't use "declare `bool found = false` outside + `if (found) break;` at each level" or "put `NEXT: ;` at the end of the loop and use `goto`" anymore.

---

## 3. High-frequency quick reference and pitfalls to avoid

When writing or reviewing C# 15 code, be sure to follow these key rules (see the corresponding `references/` documents for details):

### Union types
1. **Use `null =>` instead of `_ =>` to handle empty content**: Writing `_ =>` swallows the exhaustiveness warning for cases added in the future; writing `null =>` handles the empty value and keeps the compiler's check for new cases.
2. **Watch out for `default(UnionStruct)`**: Even if all case types are non-nullable, the `Value` of `default(Pet)` or of an uninitialized array element is still `null`. If the `switch` doesn't handle `null`, a `SwitchExpressionException` is thrown at run time.
3. **Distinguish between "matching the content" and "matching the union itself"**:
   - `pet is Dog { Breed: "Labrador" }` / `pet is Dog d` / `pet is 42` / `pet is > 0` → unwraps and tests the inner `Value`.
   - `pet is { Name: "Rex" }` / `pet is { }` / `pet is var p` / `pet is [...]` → **doesn't unwrap**; applies directly to the union instance itself.
   - `pet is Pet` reports **CS8121** (because the case types don't include `Pet`); to check for a value, write `pet is not null`.
4. **High-performance value-type unions**: The `union` shorthand boxes value types; on hot paths, hand-write a `[Union] struct` and implement the non-boxing access pattern (`HasValue` + `TryGetValue(out T)`).

### Closed hierarchies
1. **`closed` implicitly means `abstract`**: Don't write `closed abstract class` (compile error), and don't combine it with `sealed`/`static`.
2. **`closed` isn't transitive**: A subclass derived from a `closed` class is still open by default. Mark leaf subclasses `sealed` explicitly, and mark intermediate abstract layers `closed` explicitly.
3. **Generic derivation rule**: For a generic subclass that directly inherits from a `closed` class, **all of its type parameters** must appear in the base class declaration (for example, `Branch<T> : Tree<T>` is valid, `Constant<U> : Tree<int>` is invalid).
4. **Public library contract awareness**: Adding a direct subclass to a published `closed` class breaks downstream consumers' exhaustive `switch` expressions (producing new warnings). Confirm the set is really stable before releasing.

### Collection expression arguments (`with(...)`)
1. **Must be in the first position**: `with(...)` can only be the first element of a collection expression, and `dynamic` arguments aren't supported.
2. **Arrays and spans aren't supported**: `int[]`, `Span<T>`, and `ReadOnlySpan<T>` don't even support an empty `[with()]`.
3. **Doesn't participate in outer overload resolution or generic inference**: `Print([with(comparer), "a"])` still reports **CS0121** between `Print(List<string>)` and `Print(HashSet<string>)`; `Use([with(10)])` reports **CS0411**. You need to specify the target type or type arguments explicitly.
4. **Method name conflicts**: If a method named `with` is in scope, write `[@with(x), y]` in the collection expression.

### Extension indexers
1. **A named receiver parameter is required**: Indexers can only be instance members, so `seq` in `extension(IEnumerable<int> seq)` can't be omitted.
2. **Know the 4-level lookup priority**: instance explicit indexers → instance implicit `Index`/`Range` indexers → extension explicit indexers → extension implicit `Index`/`Range` indexers.
3. **Three hard limitations**: **No effect at all on `string` and arrays**; **can't be used in expression trees**; extension `Length`/`Count` doesn't participate in the preallocation optimization for collection expression spreads (`..`).

### Labeled `break` / `continue`
1. **The label must be immediately attached to the target statement**: In `a: b: while (...)`, only `b` labels the `while` loop; `break a;` / `continue a;` are compile errors.
2. **`continue` can't target a `switch`**: `break label;` can target a loop or a `switch`; `continue label;` can only target `for`/`foreach`/`while`/`do`.
3. **Can't cross a `finally` block**: As with ordinary `break`/`continue`, you can't jump from inside a `finally` to an outer label; when crossing `try` blocks, all intervening `finally` blocks are correctly executed in order.

### Memory safety preview
1. **Two-layer opt-in**: `<LangVersion>preview</LangVersion>` unlocks the pointer relaxations and the `unsafe(expr)` and `safe` syntax; only adding `<Features>$(Features);updated-memory-safety-rules</Features>` enables the *requires-unsafe* caller contract and the `[MemorySafetyRules]` attribute.
2. **Separation of responsibilities**: Under the updated model, `unsafe` on a method signature only means "the caller must be in an unsafe context"; it **no longer automatically establishes an unsafe context for the method body**. Dereferencing pointers inside the method body still requires a separate `unsafe { }` or `unsafe(expr)`, and you should also provide `/// <safety>` and `// SAFETY:` comments.

---

## 4. Read the in-depth references as needed

When performing a specific development or review task, consult the following reference files by topic for complete syntax, compiler generation details, edge cases, and full code templates:

- **Union types in full** (syntax, lowering, custom non-boxing unions, `IUnionMembers`, pattern matching table, `System.Text.Json`): [references/union-types.md](./references/union-types.md)
- **Closed hierarchies in full** (syntax, generic rules, exhaustiveness edge cases, interface convertibility, metadata, `JsonPolymorphic`): [references/closed-hierarchies.md](./references/closed-hierarchies.md)
- **Collection expression arguments in full** (constructors, `CollectionBuilder`, interface mapping table, evaluation order, ref safety, overload pitfalls): [references/collection-expression-arguments.md](./references/collection-expression-arguments.md)
- **Extension indexers in full** (declaration rules, `Index`/`Range` and list patterns, 4-level lookup order, metadata and disambiguation): [references/extension-indexers.md](./references/extension-indexers.md)
- **Labeled `break`/`continue` in full** (semantic specification, the `IDE0410` rule and 3 refactoring comparisons, `.editorconfig`): [references/labeled-break-continue.md](./references/labeled-break-continue.md)
- **Non-virtual static interface members on older runtimes** (supported/unsupported matrix, multi-targeted library design patterns): [references/static-interface-members.md](./references/static-interface-members.md)
- **Memory safety preview model in full** (old vs. new model comparison, `unsafe(expr)`, propagate and discharge boundaries, `safe`, `extern`/`StructLayout` requirements): [references/memory-safety-preview.md](./references/memory-safety-preview.md)
- **Breaking changes and upgrade checklist** (all .NET 11 Roslyn breaking changes, error code mapping, and fix templates): [references/breaking-changes-migration.md](./references/breaking-changes-migration.md)

---

## 5. Self-check list for code generation and review

Before submitting or reviewing code that uses C# 15 features, check each item:

1. **Project configuration**: Confirm `<TargetFramework>net11.0</TargetFramework>` (or that the .NET 11 SDK is installed and `<LangVersion>15</LangVersion>`); when using the memory safety preview features, confirm that `<LangVersion>preview</LangVersion>` and (if needed) `<Features>$(Features);updated-memory-safety-rules</Features>` are set.
2. **Union safety**: Check that every `switch` over a `union` avoids using `_ =>` to mask newly added cases; assess whether `default(Union)` can flow in, and handle `null =>` explicitly if necessary.
3. **Closed completeness**: Confirm that `closed` base classes don't redundantly specify `abstract`, leaf subclasses are marked `sealed`, and the closed-set commitment is confirmed before exposing it across assemblies.
4. **`with(...)` boundaries**: Confirm that `with(...)` is in the first position of the collection expression, isn't used for arrays/`Span<T>`, and causes no outer overload ambiguity or type inference failure.
5. **Extension indexer scope**: Confirm there's no attempt to extend `string` or arrays, and no extension indexer used in a LINQ `Expression<Func<...>>`.
6. **Labels and style**: Check that `goto` and redundant boolean flags have been eliminated from nested loops; if necessary, configure `csharp_style_prefer_labeled_jump_statements = true` in `.editorconfig`.
7. **Build verification**: Run `dotnet build` (consider enabling `/warnaserror` or checking the CS8509/CS8655/IDE0410 diagnostics) to verify there are no exhaustiveness or nullability warnings.
