# Coding Style Guide

This document describes the coding conventions used in ActualLab.Fusion project that differ from standard .NET conventions.

## General Principles

- The coding style documented here takes precedence over standard .NET conventions, so...
- Follow .NET and C# best practices for code style and structure, BUT if you see a different convention is used here or in the existing source code, stick to it.
- All modern C# language features are preferred over the legacy ones. In particular:
  - Use file-scoped namespaces
  - Use pattern matching
  - Use record types and default constructors
  - Use expression-bodied members
  - Use field-backed auto-properties and field keyword
  - Use nullable reference types
  - Use var instead of explicit types
  - etc.
- When in Doubt, examine existing code in the same area and match its style.

## Encapsulation and tests

**Do not widen a private member's visibility solely for testing.** Test through
existing observable behavior rather than exposing an implementation step. Do not
make a member `internal`, `protected`, or `public`, add a test-only wrapper, or use
reflection to bypass its visibility just so a test can call it.

Every project under `src/` ships as a NuGet package, so anything `public` there is
public to every app that references it, and removing it later breaks them. Make a
member `public` only when other code needs it at runtime; a test is not such a reason.
Don't switch to `internal` + `InternalsVisibleTo` instead either: that describes a
test's needs, not the design.

Extract an internal component only when it represents a meaningful responsibility,
not merely to give tests access to a private method. A comment explaining that a
member is exposed for tests does not justify the visibility change.

## Regular comments, docstrings, XML documentation comments

This section applies to **C# and TypeScript** equally. Claude has a strong
tendency to over-comment; read this section before writing a single comment,
docstring, or XML doc. The rules here are deliberately strict.

### Philosophy — when to write a comment at all

**Default to no comments.** Code is the single source of truth. Names, types,
and structure should carry the meaning; a comment that merely restates what
the code already says doesn't add information — it doubles the reading load
and goes stale the moment the code changes underneath it. Stale comments are
worse than missing ones, because both Claude and human readers may trust them
over the code.

**Write a comment only when something is not straightforward** to a reasonably
experienced developer reading at normal pace (assume "senior, but not
extremely senior" — competent but skimming, not studying). The mental test:
imagine that reader going through the file fast. If the comment wastes their
time because what follows is obvious, drop it. If it saves them time
understanding a non-obvious invariant, constraint, workaround, or subtlety
they'd likely miss on a quick read, keep it. A comment roughly doubles the
text the reader processes for that spot — it has to earn that cost.

**Don't document members by default.** Typically document the *class* (or
module/file in TypeScript) when its purpose isn't obvious from the name. For
an individual member, add a note only when its behavior is unusual: a hidden
side effect, a non-obvious precondition, surprising return semantics, a
workaround for a specific bug. If you find yourself writing a page of docs on
a single method, the method is wrong — rename it, split it, or rework its
parameters until the signature carries the meaning.

**For methods specifically:** the method name plus parameter names should
explain what it does. Reach for a comment only when they can't, and only for
the part the signature doesn't already carry.

### Types (class, struct, record, interface, enum, delegate, including nested)

- DO write a `/// <summary>` XML doc when the type's purpose isn't obvious
  from its name.
- Keep it short: **5 lines maximum, 3 lines ideal.** If a type doc keeps
  growing, split the type — don't keep writing.
- Use `<see cref="..."/>` for cross-references.

### Members (methods, properties, fields, events)

Documenting a member is the exception, not the default — see the philosophy
above. If the name already explains what the member does, **omit the comment** —
don't restate the signature in English. When a member does earn a note, the
preferred form differs by language.

**Both languages — keep it to 2 lines.** Write more only when the subtlety
genuinely needs it; past that, it's the method that needs the work, not the doc
(see the philosophy above).

**Both languages — the comment goes directly above the declaration**, above its
attributes. The reader needs it while looking at the signature, not after
entering the method, and it's the only placement that works for every member
kind — a field, a property, an expression-bodied method. What differs between
the languages is the *form*.

#### C# — a regular `//` comment

- **Don't add a *new* `/// <summary>` to a member.** `///` on members bloats
  IntelliSense with prose that ages faster than the signature. Write a regular
  `//` comment instead.
- **An existing `///` on a member stays.** Leave it alone rather than converting
  it to `//` — that's churn for nothing. But treat it as code: if you change what
  the member does, **update its doc in the same edit**, and delete it outright
  when it no longer earns its place. The same goes for a file where every member
  is already documented that way — a new member there matches its neighbours.
  ```csharp
  // Virtual so RpcClientPeer can add the ReconnectsAt shortcut; the
  // TimeSpan-only overload delegates here with kind = Connect.
  public virtual Task<RpcPeerConnectionState> WhenConnectedOrReroute(
      TimeSpan timeout, RpcTimeoutKind timeoutKind, CancellationToken cancellationToken = default)
  ```

#### TypeScript — a `/** */` docstring

- TS docstrings are much lighter than C# XML docs: no `<summary>` wrapper, and
  editors surface them on hover, where a `//` above the declaration isn't always
  shown. So here the doc comment is the default form, not the discouraged one.
- A plain `//` above the declaration is still fine for a short implementation
  note — something aimed at whoever edits the method rather than whoever calls
  it.

#### Either language — comments inside the body

The rules above are about comments describing **the member**. A comment
explaining one statement — a non-obvious line, a workaround, why this branch
exists — still belongs next to that statement, inside the body.

### Placement order for a type (top to bottom)

1. Regular `//` comment (optional, extra context not suitable for API docs)
2. Empty line (if regular comment is present)
3. `/// <summary>` XML documentation
4. `#pragma` directives (if any)
5. Attributes
6. Type declaration

Example — type doc:
```csharp
// This type is used as an extra parameter of constructors to indicate newly generated Id required

/// <summary>
/// A unit-type constructor parameter indicating that a new identifier should be generated.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly struct Generate : IEquatable<Generate>
```

Example — type doc with `<see cref="..."/>`:
```csharp
/// <summary>
/// A thread-safe object pool backed by a <see cref="ConcurrentQueue{T}"/>
/// and a <see cref="StochasticCounter"/> for approximate size tracking.
/// </summary>
public class ConcurrentPool<T> : IPool<T>
```

Example — C# statement comment (inside the body, next to what it explains):
```csharp
public Task<bool> SwitchFacing(CancellationToken cancellationToken)
{
    // Clears _deviceId so the next state-sync SwitchCamera (which may carry
    // a stale deviceId from LocalAppSettings) doesn't no-op.
    _deviceId = "";
    return _jsRef.InvokeAsync<bool>("switchFacing", cancellationToken).AsTask();
}
```

Example — TypeScript member doc (docstring above the declaration):
```ts
/** Flips front/back by facingMode so the browser picks the primary lens per facing. */
public async switchFacing(): Promise<boolean> {
    ...
}
```

## Key Differences from Default .NET Conventions


### File Organization

#### File placement:
- `src/` for the source code of ActualLab.Fusion projects
- `samples/` for sample apps
- `tests/` for test projects
- `docs/` for documentation
  
#### Line Lengths and Indentation:
- **Maximum line length**: **120 characters**
- **Line endings**: use **LF** (`\n`) for all files (not CRLF)
- **Indent sizes**:
    - **4 spaces** for C#, TypeScript, and CSS code
    - **2 spaces** for XML, JSON, YAML, and project files (instead of 4).

#### Method Parameters and Arguments Formatting:
- Maximum **4 formal parameters** on a single line (more restrictive than default)
- Maximum **6 invocation arguments** on a single line (more restrictive than default).

#### Attribute Formatting:
- Maximum attribute length for the same line: **70 characters** (more restrictive than default)
- Place field attributes on separate lines
- Place accessor holder attributes on separate lines (unless the owner is single-line).

#### Multi-targeting
- Follow the project's multi-targeting patterns with conditional compilation.

### Global Usings

`Directory.Build.props` files may define some global usings, such as:

```xml
<Using Include="ActualLab" />
<Using Include="ActualLab.Api" />
<Using Include="ActualLab.Async" />
```

Search for `<Using>` to get the full list. Avoid adding explicit usings for global usings.

### Naming Conventions

- **Private static readonly fields and constants**: use PascalCase (`ReadonlyField`)
- **All other private fields, including static ones**: use underscore prefix with camelCase (`_fieldName`)
- **Async method suffix**: Do NOT use `Async` suffix for async methods.
  The only exception is slow-path async methods inside other async methods
  (e.g., `CompleteAsync` inside `Write` method that handles the case
  when the operation cannot complete synchronously).
- **Boolean (and bool-like `int`) variables, fields and parameters**: prefix them,
  typically with `is`, `must`, or `has` — `isDisposed`, `mustPersistIndex`,
  `hasOldEntry`. A bare adjective/participle (`disposed`, `dirty`, `checkpointDue`)
  is wrong. This covers `int` fields used as flags via `Interlocked`/`Volatile`
  (`_isDirty`), and locals (`var isClosedCleanly = ...`).
- **Variables and fields storing a `Task`/`ValueTask`**: name them `XxxTask`
  (`_flushLoopTask`, `readTask`) or `WhenXxx` (`whenCompleted`) — the name must say
  it's a task, not the operation itself.
- **Fields and properties storing a `Lazy`/`LazySlim`**: name them `XxxLazy`
  (`_userIdResolverLazy`, `InstanceLazy`) — as with tasks, the name must say it's a
  lazy rather than the value it produces.
- **Synchronous companion of a `[ComputeMethod]`**: suffix it `NonComputed`, not
  `Now`/`Sync`/etc. Next to `[ComputeMethod] virtual Task<T> Foo(...)` the
  non-reactive accessor — typically reading `MutableState.Value` or other state that
  is never `Use`d — is `FooNonComputed`; the compute method keeps the bare name.
- **Services**: refer to a service by its type name, never by a shorthand. Prefer a
  member named after the type (`Commander`, `StateFactory`, `RpcHub`), and if a local
  is still needed — say, to read the service once before a loop — the local is the
  type name in camelCase (`commander`, `stateFactory`, `rpcHub`). Not `cmd`, `svc`,
  `hub`, `sf`: one service must have one name in every file.
- **`CommandR`**: use it only in namespaces, and in the project, package and folder names that
  match them. Everything else is named after `Commander`: `CommanderErrors`, `CommanderTestBase`,
  not `CommandRErrors`.

### Braces and Formatting

**Mixed brace style** that differs from consistent Allman or K&R:
- **Classes, methods, constructors**: opening brace on **next line** (Allman style)
- **Everything else**: opening brace on **same line** (K&R style)
- **Any razor code**: opening brace on **same line** (K&R style).

So in particular, the opening brace must be on **same line** (K&R style) for the following:
- Properties, accessors, local functions, anonymous methods
- If blocks, case blocks, and all other blocks that could be used inside method bodies

Example:
```csharp
// Method - brace on next line
public void MethodName()
{
    // method body
}

// Property - brace on same line
public string PropertyName {
    get => _field;
    set => _field = value;
}

// Anonymous method - brace on same line
var action = () => {
    // body
};

// Local function - brace on same line
void LocalFunction() {
    // body
}
```

### Blank Lines

These restate the ReSharper settings in [`.editorconfig`](.editorconfig), where every
number is a minimum:
- No blank line right after the opening `{` or before the closing `}` of a type or namespace
- A multi-line member is separated from its neighbours by **1 blank line**. A member is
  multi-line when it spans several lines — e.g. a method whose `=>` body is on the next line
- Between adjacent single-line members (fields, properties, one-line methods) a blank line
  is optional; one blank line may separate groups of them
- Keep maximum **1 blank line** in code (default allows more)
- See [Control-Flow Statements](#control-flow-statements) for the blank lines
  around `return`, `break`, `continue`, etc.

### Control-Flow Statements

**Control-flow statement** here means any statement that escapes the enclosing
block or jumps elsewhere: `return`, `throw`, `break`, `continue`, `goto`,
`yield return`, and `yield break`.

Such statements are the most important thing to see when you skim a method, so
the formatting exists to make them stand out. Two rules do that:

**1. A control-flow statement always gets its own line.** Never place it on the
same line as its `if`, `for`, `while`, `case`, etc.

```csharp
// Wrong
if (computed is null) return null;

// Correct
if (computed is null)
    return null;
```

**2. A control-flow statement is followed by a blank line.** The blank line
separates it from whatever follows, so the statement terminates a visually
distinct chunk of code:

```csharp
public CommandHandlerChain GetHandlerChain(ICommand command)
{
    if (command is not IEventCommand eventCommand)
        return SingleHandlerChain;

    var chainId = eventCommand.ChainId;
    if (chainId.IsNullOrEmpty())
        return CommandHandlerChain.Empty;

    return HandlerChains.TryGetValue(chainId, out var result)
        ? result
        : CommandHandlerChain.Empty;
}
```

The blank line is **omitted** when something else already provides the same
separation, or when adding it would break apart a group that reads as a single
unit:

- **The enclosing block ends right after the statement.** The closing `}` sits
  on its own line, which leaves the statement equally visible — so never put a
  blank line right before a closing brace.
- **A run of guard clauses.** Consecutive `if (...)` + control-flow pairs form
  one group; the blank line goes after the last pair, not between them:
  ```csharp
  private static object GetParameterValue(ParameterInfo parameter, ...)
  {
      if (parameter.ParameterType == typeof(CommandContext))
          return context;
      if (parameter.HasDefaultValue)
          return services.GetService(parameter.ParameterType) ?? parameter.DefaultValue!;

      return services.GetRequiredService(parameter.ParameterType);
  }
  ```
- **The next line is a `case`/`default:` label**, an `else`/`catch`/`finally`
  clause, or a preprocessor directive such as `#endif` — all of these already
  read as separators.

**3. When the control-flow statement is the last statement of a nested block,
the blank line goes after that block's closing brace** rather than before it —
unless the block itself ends the enclosing method or lambda body:

```csharp
if (handlerChains.Count == 0) {
    await OnUnhandledEvent(command, context, cancellationToken).ConfigureAwait(false);
    return context;
}

var callTasks = new Task[handlerChains.Count];
```

**4. Methods whose body ends with one or more local functions** typically have
an explicit `return;` right before the first local function, followed by a blank
line. This marks where the method's actual execution ends and makes the
local-function section unambiguous to the reader:

```csharp
protected override async Task OnRun(CancellationToken cancellationToken)
{
    // ... main body ...
    return;

    void Helper() {
        // ...
    }
}
```

### Code Style Preferences

- **Local functions** are declared at the very end of the method (preferred,
  see rule 4 above) or at its very beginning, never between its statements.
- **Expression-bodied members**: preferred for **all member types**
  including methods and constructors (default only suggests for properties/accessors).
  The `=>` arrow for one-line methods should be on the same line as return expression,
  and it's preferred to move it to the dedicated line for class method bodies,
  but not for property accessors.
- **Braces for single statements** are not required,
  typically they're used only if the statement is prefixed with a comment,
  or when it significantly improves the readability.
- **Collection expressions** are preferred over constructor-plus-`Add` code
  whenever they perform the same: `HashSet<T> set = [with(capacity), ..items];`
  compiles to the same `new HashSet<T>(capacity)` and `Add` calls. Keep the
  explicit form only where it's measurably cheaper — which matters on hot paths.
- **`=> field ??= ...;` in a `record`**: the generated `Equals` compares every
  field and the copy constructor copies them, so an instance that's been read
  differs from one that hasn't, and `with` carries a stale value. Either drop
  the cache (`=> Compute();`), or add a copy constructor resetting it to `null!`
  plus properly overridden equality — consider a reference-based one.

### Shared Fields and Memory Ordering

- **Prefer `Volatile.Read` / `Volatile.Write` over the `volatile` modifier.**
  The modifier is declared once and then silently applies to every access,
  including the many that don't need it; the explicit calls state the
  requirement where it actually matters, and make an unfenced access next to a
  fenced one look deliberate rather than accidental. It's also the only option
  where the modifier doesn't apply at all: struct-typed fields, array elements,
  locals, and `Interlocked`-managed fields (`CS0420`).
- When converting, **remove the modifier in the same edit** — keeping both
  double-fences every access and warns on `ref` passing.
- **A `lock` around the write is not a substitute for the release.** Publishing
  a newly built object under a lock still needs `Volatile.Write`.
- Annotate non-obvious accesses with a short comment saying what the barrier is
  for — publication, a guard flag, or a polled loop.

### Measuring Time

- **`Moment.CpuNow` / `CpuClock`** is the default for the time between two moments: deadlines, timeouts,
  keep-alives, delays, "how long ago". It counts device sleep on every supported OS and ignores date changes
  (WebAssembly uses a fallback, for which a forward date change looks like a sleep).
- **`CpuTimestamp`** is for short durations: metrics, traces, benchmarks. It counts sleep on Windows only,
  so never use it for a deadline, and never rely on it to exclude sleep.
- **`Moment.Now` / `SystemClock`** is only for the moments that are stored, displayed as dates, or sent to other hosts.
- Never subtract or compare the readings of different clocks.
- `Task.Delay` and timers don't count sleep. If an overdue wait matters after a wake, wait in slices
  of 10 seconds or so and recheck `CpuClock` after each, as `RetryDelayer` does.

### Using Directives

- Place using directives **outside namespace** (C# 10+ default is inside).

### Member Ordering

Members within a class should be ordered as follows:

1. **Settings-style nested type**, if any.
   The instance of this type is passed to every constructor.
   Other nested types are placed at the very end of the class.
2. **Static fields** (public readonly, then public, then private)
3. **Instance fields** (private, then internal)
4. **Instance properties and public fields** ()
    - Private, then protected properties - typically they are DI injected
    - Public properties and fields are located closer to the constructor
5. Lazy style is often preferred for DI-injected properties,
   especially in the UI-related code.
   Use `=> field ??= Services.GetRequiredService<T>()`.
6. **Constructor-like static methods** (`New*`, `Open`, `Create`, …) — they go
   **before** the constructors, including private ones.
7. **Constructors** (public, then private),
   though primary constructors are preferred.
8. **`Dispose` / `DisposeAsync`** — right **after** the constructors, not at the
   end of the type: disposal is part of the lifecycle the constructors start.
9. **Public methods**, ordered by importance/usage frequency.
10. **Protected/internal methods**.
    Use `// Protected/internal methods` comment to separate this section
11. **Private methods**, such as helper methods and utilities.
    Use `// Private methods` comment to separate this section.
12. All other nested types.
    Use `// Nested types` comment to separate this section.

#### Method order within a section

The list above decides *which* section a method lands in. Within a section,
order by call direction:

- **Never place a callee above its caller.** This is the strong rule: if `A`
  calls `B` and both live in the same section, `A` comes first. Reading
  top-to-bottom then follows the flow of control instead of jumping backwards.
  Mutual recursion is the only real exception — put the entry point first.
- **When two methods don't call each other, the higher-level one goes first.**
  The more a method is a general-purpose helper rather than a step in what the
  class actually does, the lower it belongs.
- **Pure utilities go last** in their section — small, stateless, "could almost
  be an extension method" things: comparers, parsers, formatters.
- **Public methods are the entry points**, so they run roughly in order of use:
  what an outside caller reaches for first comes first.

Example — the private section of `ConsolidatingComputed<T>`.
`OnSourceInvalidated` is what the class does; `AreOutputsEqual` is a comparison
helper it calls, so it goes last:

```csharp
    // Private methods

    private void OnSourceInvalidated(Computed invalidated)
    {
        // ...
        nextSource = AreOutputsEqual(UntypedOutput, updatedSource.UntypedOutput)
            ? updatedSource
            : null; // Invalidate
        // ...
    }

    private bool AreOutputsEqual(Result x, Result y)
    { /* ... */ }
```

For typical RPC API (interface):
1. Read methods go first.
   Typically, these are `[ComputeMethod]` methods.
2. Write methods go next,
   Typically, these are `[CommandHandler]` methods.
3. Command handler methods should have `On` prefix
   (e.g., `OnChange`, `OnUpdate`).
4. Command handler commands should be declared right after API interface
   in the same file. Their names should start with `{InterfaceNameWithoutI}_`
   prefix, e.g., `Chat_Edit` for `IChat` interface.

Special cases:
- **API implementation classes** should have the same member order
  as in the API interface.
- **DI injected services** typically follow more specific to more general
  order, so services like `ILogger` are placed at the very end of
  DI injected member set.
- If it's hard to determine the order, use alphabetical order.

Examples:
```csharp
public class Chats(IServiceProvider services) : IChats
{
    // 1. Static fields
    public static readonly TileStack<long> ServerIdTileStack = Constants.Chat.ServerIdTileStack;
    
    // 2. Dependency-injected services
    private IAccounts Accounts { get; } = services.GetRequiredService<IAccounts>();
    private IPlaces Places => field ??= services.GetRequiredService<IPlaces>();
    private ICommander Commander { get; } = services.Commander();
    private ILogger Log { get; } = services.LogFor<Chats>();
    
    // 3. Public read methods (e.g., compute methods)
    public virtual async Task<Chat?> Get(Session session, ChatId chatId, CancellationToken cancellationToken)
    { /* ... */ }
    
    // 4. Public write methods (e.g., command handlers)
    // [CommandHandler]
    public virtual async Task<Chat> OnChange(Chats_Change command, CancellationToken cancellationToken)
    { /* ... */ }
    
    // Protected methods
    
    // 5. Protected/internal methods
    [ComputeMethod]
    protected virtual async Task<ReadPositionsStat> GetReadPositionsStatInternal(ChatId chatId, CancellationToken cancellationToken)
    { /* ... */ }
    
    // Private methods
    
    private async Task<PrincipalId> GetOwnPrincipalId(Session session, ChatId chatId, CancellationToken cancellationToken)
    { /* ... */ }
}

public interface IMediaBackend : IComputeService, IBackendService
{
    [ComputeMethod]
    Task<Media?> Get(MediaId? mediaId, CancellationToken cancellationToken);
    [ComputeMethod]
    Task<Media?> GetByMediaIdScope(string mediaIdScope, CancellationToken cancellationToken);
    [ComputeMethod]
    Task<Media?> GetByContentId(string contentId, CancellationToken cancellationToken);

    [CommandHandler]
    Task<Media?> OnChange(MediaBackend_Change command, CancellationToken cancellationToken);
    [CommandHandler]
    Task OnCopyChat(MediaBackend_CopyChat command, CancellationToken cancellationToken);
}

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record MediaBackend_Change(
    [property: DataMember(Order = 0), Key(0)] MediaId Id,
    [property: DataMember(Order = 1), Key(1)] Change<Media> Change
) : ICommand<Media?>, IBackendCommand, IHasShardKey<MediaId>
{
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public MediaId ShardKey => Id;
}

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record MediaBackend_CopyChat(
    [property: DataMember(Order = 0), Key(0)] ChatId ChatId,
    [property: DataMember(Order = 1), Key(1)] string CorrelationId,
    [property: DataMember(Order = 2), Key(2)] MediaId[] MediaIds
) : ICommand<Unit>, IBackendCommand, IHasShardKey<ChatId>
{
    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public ChatId ShardKey => ChatId;
}
```

### Project-Specific Patterns

1. **Primary constructors, dependency injection, lazy DI style**:
```csharp
public class Chats(IServiceProvider services) : IChats
{
    private IServiceProvider Services { get; } = services;
    private IAccounts Accounts { get; } = services.GetRequiredService<IAccounts>();
    private IPlaces Places => field ??= Services.GetRequiredService<IPlaces>();
    private ICommander Commander => field ??= Services.Commander();  // Rarely needed
    private ILogger Log => field ??= Services.LogFor<Chats>(); // Rarely needed
}
```

   **Capture primary constructor parameters into properties in anything but a small
   type.** Using a parameter from a member body turns it into an invisible captured
   field: it isn't in the member list, and it can't be renamed or attributed like the
   properties around it. In a small type — roughly 10-20 lines — using the parameters
   directly is fine and shorter; the larger the type, the more the properties pay off.
   Field and property initializers may always use the parameters directly, as above.

   **Prefer required-but-lazy over optional dependencies.** Use
   `=> field ??= Services.GetRequiredService<T>()` rather than `GetService<T>()`
   plus null handling. Because it resolves on first use, the dependency is only
   required in hosts that actually reach that path, and a host that does reach it
   fails loudly instead of silently degrading.

   **Prefer `LazySlim<T>` over `Lazy<T>`**, and prefer `=> field ??= ...` over both.
   Reach for a lazy only when `null` is itself a result worth caching — `field ??=`
   re-evaluates on every access once the value is null.

   **Take `ILogger?` in types that can be constructed without DI** — static defaults,
   test doubles, non-DI paths — and log via `Log?.LogWarning(...)`. The
   null-conditional call skips argument evaluation entirely when there is no logger,
   and logging configuration isn't changed at runtime. Types that are always
   DI-constructed keep a non-nullable `ILogger`.

2. **API records** should be fully serializable,
   which typically implies the presence of the following attributes:
```csharp
[DataContract, MessagePackObject]
[method: JsonConstructor, SerializationConstructor]
public sealed partial record TextEntry(
    [property: DataMember(Order = 0), Key(0)] long LocalId,
    [property: DataMember(Order = 1), Key(1)] string Content)
{ }
```

3. **.ConfigureAwait(false)** must be used in all async calls
   in service layer code, and **.ConfigureAwait(true)** is typically needed
   in the UI code, if the code after `await` uses instance properties
   or fields. Otherwise, it could be `ConfigureAwait(false)`.

Here is an example of how `.ConfigureAwait(false)` can be used in the UI code:
```csharp
public override async Task Require(CancellationToken cancellationToken)
{
    var mustBeActive = MustBeActive;
    var mustBeAdmin = MustBeAdmin;
    // Instance properties are cached, so .ConfigureAwait(false) is fine from here

    var account = await Accounts.GetOwn(Session, cancellationToken).ConfigureAwait(false);
    if (mustBeAdmin) {
        account.Require(AccountFull.MustBeAdmin);
        return; // No extra checks are needed in this case
    }
    if (mustBeActive)
        account.Require(AccountFull.MustBeActive);
}
```

4. **Do not use `new TaskCompletionSource()`** directly.
   Use `TaskCompletionSourceExt.New()` or `TaskCompletionSourceExt.New<T>()` instead.

5. Two overloads similar to `.ConfigureAwait(...)` are used:
- `.SilentAwait(true/false)` awaits a task w/o throwing any exceptions
- `.ResultAwait(true/false)` awaits a task and returns `Result<T>` w/o throwing any exceptions.

6. **Prefer `FilePath` over `string` for file paths and file names.**
   Use `FilePath` from `ActualLab.IO` instead of raw strings when working
   with file paths or file names. `FilePath` provides path combination
   via `&` and `|` operators, `RelativeTo`, `DirectoryPath`,
   `FileNameWithoutExtension`, `Extension`, and implicit conversion
   to/from `string`.

| Instead of | Use |
|---|---|
| `string filePath = "/some/path"` | `FilePath filePath = "/some/path"` |
| `Path.Combine(dir, fileName)` | `dir & fileName` or `dir \| fileName` |
| `Path.GetFileName(path)` | `path.FileName` |
| `Path.GetExtension(path)` | `path.Extension` |

   See `ActualLab.IO.FilePath` for the full API.

7. **Prefer `sealed` classes and records** unless inheritance is intended.

    **Exception — proxied service types must stay unsealed.** The proxy
    generator emits a type that *derives* from the service class and overrides
    its intercepted members, so those members have to stay `virtual` — and a
    sealed type can't declare one (CS0549). This applies to every
    `IRequiresAsyncProxy` descendant, which is the base of the whole service
    hierarchy: `IRpcService`, `ICommandService`, `IComputeService` (and
    `IRequiresFullProxy`). In practice that's every service class with
    `[ComputeMethod]` or `[CommandHandler]` members.

    ```csharp
    // Correct - not sealed: the generated proxy overrides Get and every other intercepted member
    public class InMemoryKeyValueStore(
        InMemoryKeyValueStore.Options settings,
        IServiceProvider services
        ) : WorkerBase, IKeyValueStore
    {
        public virtual Task<string?> Get(string shard, string key, CancellationToken cancellationToken = default)
    }
    ```

    Nested types, records, options classes, and any other non-proxied type in
    the same file still follow the `sealed`-by-default rule.

8. **Prefer `LogFor(GetType())` over `LogFor<T>()`** for the current type in non-static context.

9. **Prefer primary constructors for services** when acceptable.

10. **Linearize nested expressions to lower the reader's load.** A sequence is easy
    to read: chained calls (`.Where(...).Select(...).ToList()`), especially with one
    call per line, and consecutive statements, each read once and set aside.
    Nesting is hard: in `Method2(Method1(...))` the reader has to hold the outer call
    open while parsing the inner one, and the cost grows with depth and with the size
    of what's nested — a record-like construction, an object initializer, a lambda.
    So when an expression nests something non-trivial, consider declaring the inner
    part in a local first, and keep that version if it reads more easily. This isn't a
    rule with a right and a wrong form; it's a question of which version the reader
    parses with less effort.

    `Commander` calls nearly always benefit, because the command is usually the bulky
    part and the call is the part that matters. Build the command in a local named
    after it, then make the call:
    ```csharp
    // Nested: the call is split around the command's construction
    await Commander.Call(new Todos_AddOrUpdate(
        session, new TodoItem(id, title, isDone)), cancellationToken).ConfigureAwait(false);

    // Linear: construct, then call
    var addOrUpdateCmd = new Todos_AddOrUpdate(session, new TodoItem(id, title, isDone));
    await Commander.Call(addOrUpdateCmd, cancellationToken).ConfigureAwait(false);
    ```
    The same applies to an `await` buried in a condition or in another expression
    (`if (!await IsReady(...).ConfigureAwait(false))`, `(await ...).ToHashSet()`):
    await into a named local, then use it.

    An exception is an awaited result that only feeds a chain of calls. It can stay
    inline when it's formatted as one chain: one call per line inside the parentheses,
    and the closing `)` opening the line that continues the chain:
    ```csharp
    var activeKeys = (await Store
        .ListKeySuffixes(shard, prefix, pageRef, cancellationToken: cancellationToken)
        .ConfigureAwait(false)
        ).Where(k => !k.StartsWith('_'))
        .ToList();
    ```

11. **Do not call `CancellationTokenSource.CreateLinkedTokenSource(...)`** directly.
    Use the `CancellationTokenExt` methods instead; both have overloads with a timeout:
    ```csharp
    // Wrong
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, StopToken);

    // Correct: two tokens
    using var cts = cancellationToken.LinkWith(StopToken);
    using var cts = cancellationToken.LinkWith(StopToken, timeout);

    // Correct: one token
    using var cts = cancellationToken.CreateLinkedTokenSource();
    using var cts = cancellationToken.CreateLinkedTokenSource(timeout);
    ```

### Test Conventions

**These rules bind new tests, not old ones.** An existing test that predates them
is fine as it is — don't sweep through the suite renaming methods or rewriting
assertions. And when you add a test to a file that already does things its own
way, **match the file**: local consistency beats a file that follows two
conventions at once.

#### Test Method Naming
- **Use PascalCase without underscores.** Bad: `Reconnect_Within_Timeout_Yields_Fresh_Value`.
- **Prefer the `Should` phrasing** — name the test after the expected behavior,
  embedding `Should` (or `ShouldNot`): `<Subject>Should<ExpectedBehavior>`.
- Good: `QueryablePaginationShouldTranslateToSql`,
  `RedirectUrlHelperShouldBeReplaceableForAllEndpointFamilies`
- Avoid names that state a fact instead of the expected behavior —
  `EnglishFallbackIsComplete` should be `EnglishFallbackShouldBeComplete`.
- Much of this repo predates the rule and names tests after the scenario
  (`BasicTest`, `ConcurrentTest`, `ReconnectMatrix`). Those stay; so does a new
  case added to such a file.

#### Assertions
- **Use FluentAssertions** — assert with the `.Should()` API
  (`actual.Should().Be(expected)`, `collection.Should().BeEquivalentTo(...)`),
  not raw xUnit `Assert.Equal` / `Assert.True`.
- **Exceptions are the exception**: `Assert.Throws`, `Assert.ThrowsAsync` and
  `Assert.ThrowsAnyAsync` are the established form here, and they return the
  caught exception — usually the very thing the test asserts on next.
- Pass the `because` reason argument when the failure isn't self-explanatory, so
  a red test names the invariant that broke.

#### AAA Pattern (Arrange-Act-Assert)
New tests use the AAA pattern with lowercase comments:

```csharp
[Fact]
public void AsTimeoutShouldMapInfiniteSecondsToInfinite()
{
    // arrange
    var seconds = new[] { 0d, 1d, double.PositiveInfinity };

    // act
    var timeouts = seconds.Select(TimeSpanExt.AsTimeout).ToArray();

    // assert
    timeouts.Should().Equal([TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpanExt.Infinite]);
}
```

- **arrange**: set up the test data and dependencies
- **act**: execute the code being tested
- **assert**: verify the expected outcome
- When arrange is trivial its comment can be omitted, but act and assert should
  always be present.

### Disabled/Silenced Warnings

Search for `<NoWarn>` to see the list of disabled warnings.

See [`.editorconfig`](../.editorconfig) for the complete list of silenced analyzer warnings.

### Trimming and Native AOT Warnings (IL2xxx, IL3xxx)

Fusion can't be fully trim-safe: serializers are pluggable, and proxies, RPC and command handling
rely on reflection. What we guarantee instead is **no false positives**: an app that only uses
Fusion's high-level features &ndash; registers services, compute methods, clients, commands,
serializer packages &ndash; gets no trimming or AOT warnings from ActualLab code. A warning should
reach the user only when they call a low-level API that obviously relies on reflection.

- **Suppress where the user can't do better.** Code reached only through registration, builders,
  module initializers, CodeKeeper blocks or serializer/formatter infrastructure gets
  `[UnconditionalSuppressMessage]` in place, with a `Justification` stating the assumption (e.g.
  "We assume serializable types are fully preserved"). Put it on the narrowest member; use the
  type only when the whole type is reflection-based (CodeKeeper extensions, formatter registries).
- **Don't propagate it to the caller.** `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]` on a
  member that registration calls would surface the warning in every app. Keep them for low-level
  APIs whose callers pass the types or names to reflect on (e.g. `TypeRef.Resolve`), where the
  caller can see and own the risk.
- **Never use `#pragma warning disable IL*`.** A pragma silences only the build-time analyzer; the
  trimmer and the AOT compiler still report the warning in every app that publishes.
  `[UnconditionalSuppressMessage]` is compiled into the IL, so both honor it. Project-level
  `<NoWarn>` for IL codes is acceptable only in projects that are never trimmed (server-side
  projects, tests).
- **A suppression must hold for plain trimming too, not only NativeAOT.** NativeAOT compiles each
  closed generic, so `Activator.CreateInstance<T>()` there is a direct constructor call. The IL
  trimmer analyzes a generic definition once: inside a generic type, `Activator.CreateInstance<T>()`
  or `CodeKeeper.Keep<T>()` with an unannotated `T` keeps nothing, and the IL2091 it reports is
  real. Root each concrete type where the trimmer can see it instead &ndash; e.g.
  `static TypeSchema() => CodeKeeper.Keep<Any>();` &ndash; and verify with a trimmed (non-AOT)
  publish as well as the NativeAot sample. A type-level `[DynamicallyAccessedMembers]` doesn't help
  for a type that only appears as a type argument.
- **Don't make source generators emit unanalyzable code.** A `new()` constraint (or a
  `[DynamicallyAccessedMembers]` annotation) on a type parameter of a serializable generic type
  makes MessagePack's generated resolver report IL2055 in every app. Avoid such constraints; for a
  formatter that needs one anyway (e.g. `where T : struct`), add
  `[ExcludeFormatterFromSourceGeneratedResolver]` and let `[MessagePackFormatter]` find it.
- **Verify with the NativeAot sample.** Publish it with `-p:TrimmerSingleWarn=false` and check that
  no warning points into `src/`; the remaining ones come from third-party serializers and the BCL.

## TypeScript

TypeScript follows the C# [Control-Flow Statements](#control-flow-statements)
rules verbatim: `return`, `throw`, `break`, `continue`, and `yield` always get
their own line, and each is followed by a blank line except in the cases listed
there (block closing right after it, a run of guard clauses, `case`/`else`/`catch`
following it).

TypeScript uses the same member-section comments as .NET:
- Order class members similarly to .NET classes: static fields first, then
  instance fields/properties, constructor-like setup, public methods,
  protected/internal-style helpers, private methods, and nested/local types
  or constants last when applicable.
- Put private helper methods under a `// Private methods` section.
- If protected/internal-style helpers are needed, use `// Protected/internal methods`
  before them and keep `// Private methods` below that section.
- Do not create ad hoc alternatives such as `// Helpers`, `// Utilities`, or
  `// Internals` when the .NET section names apply.

Example:
```ts
// Wrong
if (Api._isDotNetRpcConnected === value) return;

// Correct
if (Api._isDotNetRpcConnected === value)
    return;

Api._isDotNetRpcConnected = value;
```

### Single-caller helpers are nested and named `impl`

A helper with exactly one caller is nested inside that caller's body rather than
declared at module scope, and it is named simply `impl` — the `xxx` prefix is
redundant once it is scoped to its only caller.

A separate top-level `fooImpl` makes the reader follow an indirection to find the
body. Nesting keeps the implementation directly under the function it serves, with
closure state and parameters visible at one level.

```ts
export function foo(opts: FooOptions): OperatorAsyncFunction<TIn, TOut> {
    const { thing } = opts;
    return source => {
        return from(impl());

        async function* impl(): AsyncIterable<TOut> {
            for await (const item of source) // source, thing: closure-captured
                yield transform(item, thing);
        }
    };
}
```

`impl` takes no parameters when it wraps an async iterable — closure capture of
the source, the options and any factory-built collaborators is just as clear, and
threading them through a parameter list buys nothing. Parameter lists are for
top-level functions with more than one caller.

A helper with multiple callers, or one that exists as a test seam, stays a
top-level function with a descriptive name.

### Measuring time: `monotonicClock`, `performance.now()`, and `Date.now()`

**`monotonicClock.nowMs()`** from `@actuallab/core` is the default for anything that decides whether some time
has passed: a timeout, a deadline, a keep-alive watchdog, a health-check cycle, a presence deadline,
a reconnect delay. It never goes backward and counts device sleep. A forward date change still looks like
a sleep to it, so when an early expiration is worse than a late one, use `awakeClock`: it ignores date changes,
but counts sleep only where `performance.now()` does.

**`startTimer`** replaces `setTimeout` for a wait that must not be late after a sleep. `setTimeout` may not count
sleep, so a 25-second watchdog may need 25 more seconds after the wake; `startTimer` rechecks `monotonicClock`
at least every 10 seconds.

**`performance.now()`** measures short intervals: a duration to log, a velocity, an animation's progress, or
anything that is divided by to produce a rate. It may not advance while the device sleeps, so don't base
a deadline on it.

**`Date.now()`** is only for a wall-clock instant that outlives the process or leaves it: a timestamp that's
persisted, sent to the server, serialised, or shown to a user. Don't measure time with it, even when the threshold
is in seconds: a backward date change freezes such a deadline until the date catches up. It's also quantised to
a whole millisecond, so a velocity built from it can be wrong by a large factor: two events a frame apart
that happen to land in the same millisecond pair make a 50px frame read as 50,000 px/s.

Never mix them: their epochs are unrelated. A `Date.now()` value compared against a `performance.now()` one is out
by about 1.7e12, so every such comparison is silently true. `monotonicClock` is worse in this sense: it starts
at `Date.now()`, so its readings look like dates, but drift away from them.
