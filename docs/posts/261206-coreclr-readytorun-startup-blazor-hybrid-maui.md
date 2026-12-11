---
description: Everything we did to improve the mobile cold start of Voxt, a Blazor Hybrid app on MAUI, on CoreCLR + ReadyToRun. First, removing JIT work from startup, which made CoreCLR as fast as Native AOT. Then an uncompressed assembly store, no startup no-GC region, the system splash screen, script preloads and a smaller JavaScript bundle. Also why a client-side cache matters more than any of these, and what didn't help.
image: /img/og/261206-coreclr-readytorun-startup-blazor-hybrid-maui.jpg
---

# Improving CoreCLR + R2R Startup of a Blazor Hybrid App on MAUI

**Published:** 2026-12-06 by Alex Yakunin

<img src="/img/og/261206-coreclr-readytorun-startup-blazor-hybrid-maui.jpg" alt="Startup changes and their savings in Voxt, a Blazor Hybrid app on MAUI: time to first screen went from 650 ms to 480 ms" style="width: 100%; max-width: 900px; border-radius: 8px;" />

[Voxt](https://voxt.ai) is a .NET MAUI Blazor Hybrid app, so its first screen is rendered in a
WebView. In [.NET 11: CoreCLR + ReadyToRun Beats Native AOT on Mobile](./261205-dotnet-11-coreclr-readytorun-vs-native-aot-mobile.md), we compared the two
runtimes on it. This post describes everything we did to make it start fast on CoreCLR + R2R. Removing the JIT work
from startup helps on Android; on iOS, where there's no JIT, the same changes cut the time spent in
the interpreter. The other changes were measured on Android, and most of
them apply only there: on iOS, the ones that also apply (script preloads and a smaller JavaScript
bundle) made no measurable difference in the app's WKWebView.

Blazor Hybrid means the UI is HTML rendered by the platform's WebView: the Chromium-based Android
System WebView on Android, and WKWebView on iOS. Blazor components run in .NET, in the app's
process, and send DOM changes to the WebView, which renders them. So a cold start includes starting
the WebView, loading the page and its scripts, and rendering the first frame, and the app can't
change much of that.

On Android, part of this work also lands on the app's main thread. JavaScript runs in WebView's
separate renderer process, but WebView's browser side (its initialization, navigation, and the
messages between JavaScript and .NET) runs on the app's main thread, the same thread that starts
.NET and runs Blazor's dispatcher. On iOS, WKWebView loads the page, runs JavaScript and renders in
separate WebKit processes, and the app's main thread only makes API calls and receives messages.

On a Galaxy S26 Ultra, Chromium's own initialization takes 30–35 ms of the main thread, and it waits
behind the activity launch, so the first WebView is created about 230 ms after the process starts.
The renderer then spends ~100 ms parsing and evaluating our JavaScript bundle (measured when it was
4.5 MB), and drawing the first WebView frame is the longest single block on the main thread during
launch. We don't have an exact split, but by our estimate the WebView accounts for a third or more of
the 480 ms it now takes to show the first screen.

The short version:

1. **First, remove the JIT work from startup.** Initially, CoreCLR + R2R was 15% slower than
   Native AOT, almost entirely because of the JIT. A startup profile, no code generated at runtime and
   no tier-1 rejit during startup closed that gap.
2. **Past that point, the JIT doesn't matter.** Cutting the number of methods JIT-compiled at startup
   further, from ~290 to ~50, made no measurable difference.
3. **Then turn off two .NET for Android defaults**: the compressed assembly store, and the startup
   no-GC region, which our app overflows, so it ends with a GC. This saved 84 ms.
4. **The rest came from the Android and web side**: how the app holds the splash screen, and how its
   scripts are loaded. On a Galaxy S26 Ultra, the time to the first screen went from 650 to 480 ms,
   and CoreCLR + R2R now starts 10% faster than Native AOT.
5. **None of this would matter if the first screen waited for the network.** Voxt renders it from
   Fusion's client-side cache, before the server has answered a single call.

## Results

These are the changes we made after [removing the JIT work](#removing-jit-work-from-startup) from
startup. All times are medians over cold starts of a Release build on a Galaxy S26 Ultra, from process
start to the first rendered screen, which is when the app removes the splash screen. The first four changes
were measured one after another, each against the build before it. The bundle changes were measured
later, against a baseline build run interleaved with them, so their rows aren't part of the same
chain. WebView preloading was done months earlier, so it's already in the 650 ms baseline, and we
don't have a clean measurement of it; its row is an estimate:

| Change | Saved |
|---|---|
| [Uncompressed assembly store](#uncompressed-assembly-store) | 42 ms |
| [No startup no-GC region](#no-startup-no-gc-region) | 42 ms |
| [Script preloads](#script-preloads) | 18 ms |
| [The system splash screen holds the splash](#the-system-splash-screen-holds-the-splash) | 41 ms |
| [maplibre-gl loaded on demand](#a-smaller-javascript-bundle) | 13 ms |
| [Other large libraries loaded on demand](#a-smaller-javascript-bundle) | ~4 ms (estimated) |
| [WebView preloading](#preloading-the-webview), done earlier | 10–30 ms (estimated) |

| Galaxy S26 Ultra | Before | After |
|---|---|---|
| Time to first screen | <span style="white-space: nowrap;">650 ms <span style="background: rgb(91,161,87); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.35×</span></span> | <span style="white-space: nowrap;">**480 ms** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |

## Why the first screen doesn't wait for the server

Everything in this post assumes that the first screen doesn't depend on the network. That's true for
Voxt, but it isn't for most apps.

Voxt's client talks to its server through ActualLab.Rpc, and the data it shows comes from Fusion
compute methods. Fusion keeps the results of remote compute method calls in a persistent client-side
cache, which Voxt stores on the device with [Kvasar](https://github.com/ActualLab/Kvasar), our
embedded, encrypted key-value store. This enables
[speculative execution](../PartAC.md#_2-speculative-execution-with-persistent-cache): a remote compute
method call that has a cached result returns it right away, so the UI code runs and renders the first
screen speculatively, before the server confirms any of these values. The client then asks the server
to confirm them, and if one of them has changed, Fusion invalidates it, and the UI re-renders with the
new value.

This is what a cold start on the Galaxy S26 Ultra looks like. The times are from .NET start, which is
~100 ms after process start:

| Event | Time |
|---|---|
| RPC connection established | 0.32–0.33 s |
| Chat list loaded | 0.32–0.34 s |
| First screen | 0.36–0.38 s |
| Server confirms the cached values | ~1.5 s |

- **Up to the first screen, the app reads ~290 values from the cache**, and all of them are there. It
  has only 4 RPC calls in flight at that point, and the UI doesn't wait for any of them.
- **The values come from 33 remote compute methods**, e.g. `IChats.GetNews`, `IContacts.GetSummary`,
  `IAuthors.GetMine`, `IUserSettings.Get`, `IChats.Get` and `IUsers.Get`, plus the local compute
  methods built on them.
- **About 1.1 s after the first screen, the client sends 349 calls** to confirm the cached values. This
  delay is intentional: Voxt sets Fusion's `RemoteComputedCache.HitToCallDelayer` so that every call
  resolved from the cache waits until 1.5 s after the app starts before it's sent to the server. Calls
  that miss the cache go out right away. So during startup the client doesn't spend CPU time on
  sending these calls and processing their results, and that time goes to rendering the first screen.
  The server answers all of them within ~120 ms. The minimum round-trip time from the phone to our
  server is 79 ms.

Now consider an app that gets the same data over HTTP, gRPC or GraphQL, without a client-side cache.
It can start rendering only after the connection is up (0.33 s here) and the data has come back:

- **Even in the best case, that's ~0.45 s or later**: the connection, plus at least one round trip
  (79 ms), plus server time. Voxt has already rendered its first screen by 0.36 s. And this best case
  assumes all ~290 values come back in a single round trip.
- **In practice, requests depend on each other.** The app gets the chat list first, then the chats,
  authors and contacts it refers to, and each level adds a round trip and server time.
- **Caching HTTP responses doesn't fix this.** A cached response doesn't tell the app when it becomes
  stale, so the app either shows data that may be wrong or waits for the server anyway. Speculative
  rendering from a cache works only if the server invalidates what it changes, and that's what
  Fusion does.

So without a client-side cache with invalidation, the first screen waits for the network, and the
optimizations below change the startup time much less than the network does.

## Removing JIT work from startup

Initially, CoreCLR + R2R was about 15% slower than Native AOT on the Android emulator, and almost all
of that difference was JIT: a trace showed 3,846 methods JIT-compiled during startup. After the
changes below, it compiled 433, and the difference was gone.

**1. A fresh startup profile.** R2R can only precompile what it knows will run, and for generic code
it has to be told which instantiations to compile. A startup profile (a `.mibc` file) is that list:
we record a `.nettrace` of a cold start with `dotnet-trace`, convert it with `dotnet-pgo create-mibc`,
and pass it to crossgen2 with `PublishReadyToRunPgoFiles`. A profile goes stale as code changes, so
we re-record it. We record profiles on Android, Windows and iOS, merge them, and every platform
compiles against the union: a merge only adds coverage.

**2. A fix for a crossgen2 bug.** crossgen2's `.mibc` reader skips an entry whose method doesn't
resolve, and silently drops the entry after it as well
([dotnet/runtime#138631](https://github.com/dotnet/runtime/issues/138631)). A union of profiles from
several platforms has many such entries, so on Android only 14 of 444 fresh startup methods got
compiled. We first worked around it with a small tool that writes every entry of the merged profile
twice. Now it's fixed in
[ActualLab.Crossgen2.Patched](https://github.com/ActualLab/ActualLab.Crossgen2.Patched) 11.0.0.4.

**3. No code generation at startup.** Every `DynamicMethod` and compiled `Expression` is JIT-compiled
on first use, and R2R can't precompile it, because it doesn't exist at build time. Most of it came
from Fusion, which the [next section](#getting-rid-of-runtime-code-generation) describes. Besides
Fusion, it was Blazor's `DefaultComponentActivator`, which compiles an `Expression` per component type
when dynamic code is supported; the app now has its own activator.

**4. Precompiled `AggressiveOptimization` methods.** crossgen2 never precompiles methods marked with
`[MethodImpl(MethodImplOptions.AggressiveOptimization)]` for a target with a JIT, so they're
JIT-compiled on every start. Fusion 16.1.8 removed it from seven methods. But CoreLib uses it too, e.g.
on `AsyncTaskMethodBuilder<T>.AwaitUnsafeOnCompleted<TAwaiter>`, and an app gets one instantiation of
it per result and awaiter type it awaits on. ActualLab.Crossgen2.Patched 11.0.0.3 adds an opt-in
`--compile-aggressive-optimization` option that precompiles these methods like any other:

```xml
<ActualLabCrossgen2CompileAggressiveOptimization>true</ActualLabCrossgen2CompileAggressiveOptimization>
```

On the Android emulator, it halved the methods JIT-compiled before the first screen, from ~140 to ~65.
The runtime doesn't re-tier these methods, so a vectorized hot loop marked this way stays on the
baseline instruction set: use it with partial R2R, which compiles only what the profile lists.

**5. No tier-1 rejit during startup.** Tiered compilation counts calls into R2R code too, and compiles
hot methods again at tier 1. Of 1,675 methods JIT-compiled during one Android cold start, ~1,200 were
such promotions. Delaying call counting until startup is over cut the number ~15×:

```xml
<RuntimeHostConfigurationOption Include="System.Runtime.TieredCompilation.CallCountingDelayMs" Value="15000" />
```

`TieredCompilation_CallCounting=0` doesn't do the same thing: it disables counting, so every method is
promoted as soon as the delay expires.

### Getting rid of runtime code generation

Fusion used to generate a lot of code at runtime: constructor delegates for closed generic types
(compute method functions, RPC calls, serializers), property getters and setters, and `ArgumentList`
invokers, which call a service method with the arguments of an RPC call. A trace of Voxt's startup
on Android found 398 `DynamicMethod`s from Fusion's constructor delegates alone.

A typical case is creating an instance of a generic type closed over a type that's known only at
runtime. The usual way to do this fast is to compile a constructor delegate:

```cs
// Builds and JIT-compiles a new delegate for every resultType
var ctor = typeof(Result<>).MakeGenericType(resultType).GetConstructor([resultType, typeof(Exception)])!;
var pValue = Expression.Parameter(resultType);
var pError = Expression.Parameter(typeof(Exception));
var factory = Expression.Lambda(Expression.New(ctor, pValue, pError), pValue, pError).Compile();
```

What works without that is precompiled generic code reached through a single `MakeGenericType` call: a
generic class closed over the types at hand, whose code crossgen2 and ILC can compile ahead of time.
Fusion has several kinds of these.

#### Generic instance factories

A `GenericInstanceFactory` subclass returns a delegate or an object that works with `T`.
`GenericInstanceCache` creates one factory per closed type and caches what it produces:

```cs
public sealed class NewErrorFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
{
    public override object Generate()
        => (Func<Exception, IResult>)(static e => new Result<T>(default!, e));
}

public static IResult NewError(Type resultType, Exception error)
    => GenericInstanceCache
        .GetUnsafe<Func<Exception, IResult>>(typeof(NewErrorFactory<>), resultType)
        .Invoke(error);
```

The lambda inside `NewErrorFactory<T>` is ordinary code, so R2R precompiles it for the instantiations
the startup profile lists. Fusion has 36 of these factories. Since Fusion 16.1.4, compute method
functions, RPC calls, MessagePack and MemoryPack serializers, `CommandContext` and `Completion` are
created through them, so creating one is a delegate call rather than a generated constructor.

#### Static invokers

To call a method with an `ArgumentList`, Fusion creates an open-instance delegate of the method's exact
signature, e.g. `Func<TService, T0, TResult>`, and passes it to a generic invoker closed over the same
types:

```cs
public sealed class StaticFuncInvokerFactory<TTarget, T0, TResult> : StaticInvokerFactory
{
    public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
    {
        var method = (Func<TTarget, T0, TResult>)untypedMethod;
        return (target, args) => method.Invoke((TTarget)target!, args.Get<T0>(0));
    }
}

// For a given MethodInfo:
var delegateType = typeof(Func<,,>).MakeGenericType(targetType, argType, returnType);
var factoryType = typeof(StaticFuncInvokerFactory<,,>).MakeGenericType(targetType, argType, returnType);
var invoker = ((StaticInvokerFactory)Activator.CreateInstance(factoryType)!)
    .Create(method.CreateDelegate(delegateType));
```

Since Fusion 16.2.28, Native AOT apps and clients on WebAssembly, Android and iOS use these. Servers
and desktop apps keep `DynamicMethod`s, which are 1.1–1.6× faster per call, unless you set
`ArgumentList.PreferDynamicInvokers` to `false`.

#### Reflection before delegates

A delegate pays off only if it's called many times. `ActivatorExt.CreateInstance` and Fusion's
property getters use plain reflection until a member is used often enough to pay for a delegate. On
.NET 11, building a constructor delegate costs ~25 µs, and a reflection call ~0.2 µs.

### Past that point, the JIT doesn't matter

Later, we went further:

- We refreshed the startup profiles.
- We switched to source-generated JSON for every type passed to and from JavaScript.
  System.Text.Json's reflection path emits `DynamicMethod` getters, and these have to be JIT-compiled.
- Fusion 16.2.28 calls RPC methods on clients through precompiled
  [static `ArgumentList` invokers](#static-invokers)
  instead of `DynamicMethod`s. Before that, each RPC system call the app made before the splash was
  removed cost a `DynamicMethod` JIT-compiled with full optimization, ten in total.

The number of methods JIT-compiled at startup dropped from ~290 to ~50, and JIT time from 35 to ~10 ms.
Startup time didn't change measurably, and neither did its variance.

## What else helped

### Uncompressed assembly store

.NET for Android packs the app's assemblies into an assembly store and compresses each one with zstd
at level 22. At startup, the host decompresses every assembly in full. That includes the 28.6 MB
composite R2R image, which CoreCLR then copies twice more. Storing the assemblies uncompressed saved
42 ms. zstd at level 1 recovered only 16 of them.

```xml
<AndroidEnableAssemblyCompression>false</AndroidEnableAssemblyCompression>
```

It costs size: the installed store grows from 24 to 96 MB, and the APK grows by 6 MB.

If the app uses Sentry, its build targets block this property: they guard against a crash that
happens on Mono only. We set it to `false` only around the two SDK targets that read it.

### No startup no-GC region

.NET for Android starts the app inside a 24 MB no-GC region. Our first render allocates more than
that. So on every start, the region ended with a .NET GC plus a full Java GC through the GC bridge,
which took 30–45 ms on the main thread. Turning the region off saved 42 ms:

```xml
<_AndroidEnableStartupNoGCRegion>false</_AndroidEnableStartupNoGCRegion>
```

The underscore means it's an internal property of the SDK, so check that it still exists after an SDK
upgrade.

### Preloading the WebView

The first WebView an app constructs loads Chromium, the WebView implementation, and by default this
happens on the main thread, right when MAUI creates the `BlazorWebView`. We start it much earlier
on a background thread: at the end of `CreateMauiApp`, the app calls
`WebSettings.GetDefaultUserAgent` on a pool thread, which loads Chromium, while the DI container is
built in parallel. The page attaches the WebView only when both are ready, and until then the system
splash screen stays up.

Never wait for the preload on the main thread: Chromium posts part of its initialization back to the
main thread, so blocking there deadlocks. Before this change, constructing the WebView cold on the
main thread, plus waiting there for the container, caused ANRs on slow phones.

On the Galaxy S26 Ultra, this moves 10–30 ms off the main thread. On slow phones, where loading
Chromium takes longer and where the ANRs came from, the gain should be much larger, but we don't
have a clean A/B there.

### Script preloads

The WebView requested the startup scripts one after another: `websplash.js`, then `blazor.webview.js`,
then `bundle.js`. Preloading them from the `<head>` of `index.htm` (`<link rel="preload" as="script">` for the classic
scripts and `<link rel="modulepreload">` for the bundle) lets the WebView fetch them in parallel, which
saved 18 ms. A preload is used only if its `href` matches the script's URL exactly, including the
`?v=` hash the build appends.

### The system splash screen holds the splash

We used to hold the splash screen with a pre-draw listener that returns `false` until the app is
ready. While the listener blocks drawing, Android retries the traversal on every frame. So every
message posted to the main thread, including the Blazor dispatcher's and the WebView's JS → .NET calls,
waited for the next vsync: about 41 such waits in about 11 bursts during startup.

Now the system `SplashScreenView` holds the splash. Its fade starts on
`WebView.PostVisualStateCallback`, which fires when the WebView has drawn the page, and steps once per
frame over 100 ms. This saved 41 ms at our mark, which is set when the app removes the splash. We
didn't measure when the splash visually disappears.

### A smaller JavaScript bundle

maplibre-gl was 980 KB, 38% of `bundle.js`. Loading it on demand saved 13 ms. We then did the same
with Swiper (190 KB), highlight.js (114 KB) and both QR libraries (110 KB), which should save another
~4 ms judging by their size. `bundle.js` went from 2.57 MB to 1.17 MB. About 8 s after the first
render, the app prefetches these modules into the HTTP cache without parsing them, so they load
quickly when they're needed.

The video-call code (~158 KB) stays in the bundle: it shares about 20 stateful modules with the rest of
it.

## What didn't help

- **An R2R image laid out in first-use order** (a patched `dotnet-pgo --order-weights` plus crossgen2
  `--method-layout`): no difference with either a compressed or an uncompressed store. The image is in
  the page cache and is copied in full anyway.
- **A smaller startup profile.** A profile with 27,000 methods starts as fast as one with 64,000, even
  though it leaves ~1,000 methods to the JIT instead of ~60. It only makes the APK 2.5–3.4 MB smaller.
- **Removing Sentry from startup**: no difference, because the app already initializes Sentry much
  later in the process. If startup time matters to you, do the same: Sentry's initialization is
  slow, and when we initialized it early, it added a lot to our startup time.
- **Starting Chromium even earlier** than the [preload](#preloading-the-webview) does, e.g. with
  `WebViewCompat.startUpWebView`. Chromium's main-thread initialization is queued behind the
  activity launch anyway, so there's at most ~10 ms to gain.
- **Web assets stored uncompressed in the APK**: no difference, and the APK grows by 5.3 MB. Deflate
  is cheap to decompress, unlike zstd at level 22.
- **Minifying `bundle.js`** (4.5 MB unminified vs 2.57 MB minified): no measurable difference.
  V8 fully parses and compiles a function only when it's first called, and only pre-parses the
  rest, so most of the cost follows the code that actually runs at startup, and minification
  doesn't change that. With the amount of JavaScript we have, the gain is too small to
  see, but minification is still worth doing in general.
- **A V8 code cache for `bundle.js`.** Parsing the bundle takes ~52 ms and evaluating it ~50 ms, so a
  code cache looked promising. This is what we found:
  - **Through `ShouldInterceptRequest`, it's impossible.** Chromium builds an intercepted response
    without a response time, and Blink drops the code cache of a response that doesn't have one.
  - **From a service worker's `CacheStorage`**, the cache works for classic scripts only. V8 includes
    "is a module" in the cache key, so a module bundle is always parsed again. And a registered
    service worker delays the page by 13 ms.
  - **From an HTTP server inside the app, on 127.0.0.1**, with a classic bundle, the cache is used and
    main-thread evaluation drops from 35–50 ms to 21–26 ms. But .NET startup gets 36 ms slower, and
    the first screen appears 32 ms later.
  - **V8 compile hints** (`//# allFunctionsCalledOnLoad`) made startup 28 ms slower.
  - **On Windows**, with WebView2, the app starts in ~1.01–1.02 s with a module bundle, a classic
    one, and a classic one served from loopback alike.
  - **WebKit (iOS, macOS)** has no persistent bytecode cache at all.

## CoreCLR vs Native AOT, after all of this

Some of these changes help only CoreCLR: the uncompressed assembly store and the refreshed startup
profiles. The splash screen, the script preloads and the smaller bundle help both runtimes. Both builds
below are from the same commit:

| Galaxy S26 Ultra | CoreCLR + R2R | Native AOT |
|---|---|---|
| Time to first screen | <span style="white-space: nowrap;">**480 ms** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">534 ms <span style="background: rgb(54,184,91); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.1×</span></span> |
| APK | <span style="white-space: nowrap;">**61.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">133.4 MB <span style="background: rgb(178,106,76); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.2×</span></span> |

The ranges don't overlap: CoreCLR starts in 456–502 ms, Native AOT in 506–586 ms. The whole difference
appears during .NET startup: the app is created at 316 ms on CoreCLR and at 384 ms on Native AOT, 68 ms
later. Native AOT makes up 14 ms of that by the time the first screen is rendered.

## iOS

On the iPhone, we still ship full composite R2R. For the reason, see
[iOS: full R2R, not partial](./261205-dotnet-11-coreclr-readytorun-vs-native-aot-mobile.md#ios-full-r2r-not-partial). The script preloads
and the smaller bundle made no measurable difference there: the app reaches its chat list in 760 ms at
best and 780 ms typically, against 765–780 ms at best before these changes. The other changes in
[What else helped](#what-else-helped) are specific to Android. The `.mibc` reader fix matters most for the iOS build: iOS has no
JIT, so a method that isn't precompiled because its profile entry was lost runs in the interpreter.
