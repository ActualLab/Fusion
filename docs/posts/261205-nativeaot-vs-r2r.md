---
description: We measured NativeAOT against CoreCLR + ReadyToRun on Voxt, a MAUI Blazor Hybrid app built on Fusion. With a startup profile and partial composite R2R, CoreCLR starts as fast as NativeAOT, ships a 2.5× smaller APK, builds 4× faster, and doesn't need static roots for everything the app may instantiate at runtime.
---

# NativeAOT vs CoreCLR + ReadyToRun: Same Startup, a Fraction of the Size

**Published:** 2026-12-05 by Alex Yakunin

> **Disclosure:** I am the author of Fusion, and Voxt (ActualChat) is our app. Claude did most of the
> builds and measurements described here and wrote parts of this post.

[Voxt](https://voxt.ai) is a chat app built on Fusion: a .NET MAUI Blazor Hybrid client for Android,
iOS, Windows and macOS, and a server. In .NET 11, MAUI apps on Android, iOS and Mac Catalyst run on
CoreCLR by default (Mono is still available as an opt-in), and on Android, Release builds are
precompiled with ReadyToRun (R2R) by default. NativeAOT is the other option .NET offers, and it's an
opt-in build in our app.

We compared the two on all four platforms. The short version:

1. **CoreCLR + R2R starts about as fast as NativeAOT**, once it has a good startup profile and nothing
   at startup generates code at runtime. On a Galaxy S26 Ultra, NativeAOT removes the splash screen
   4% sooner; on an iPhone 13 Pro, it's 12% slower.
2. **CoreCLR + R2R is much smaller.** The Android APK is 2.5× smaller, and the iOS app bundle is 1.5×
   smaller.
3. **NativeAOT builds take 4× longer and need about 32 GB of RAM.** Its compiler alone uses 23.5 GB to
   build our Android app.
4. **NativeAOT's main cost is static roots.** It can't run anything it didn't compile, so everything
   the app may instantiate at runtime has to be rooted statically. For an app built on RPC and
   serialization, that's nearly every type that goes over the wire and all the generic code that
   handles it. Fusion's generic instance factories, `CodeKeeper`, the roots its source generators
   emit, and a 3,200-line tool in our app exist almost solely for this.
5. **CoreCLR's problem is that it's new on Android and iOS.** To make it usable there, we had to ship
   our own crossgen2 build with three upstream fixes. With them, it works.

> **Important (Android, .NET 11.0.0):** on arm64 phones without LSE atomics, which are mostly older
> and low-end ones, the runtime rejects the whole R2R image because of a crossgen2 bug, and the app
> JIT-compiles everything at startup. Point 1 holds on these phones only with a patched crossgen2,
> until a .NET 11 servicing release ships the fix. See
> [Android: phones without LSE atomics](#android-phones-without-lse-atomics).

## What I expected

I've always assumed that CoreCLR + R2R is the better option for an app like ours, and the reason is
size. Size is an inherent problem of NativeAOT: it has to compile every method the app can possibly
reach, with every generic instantiation it needs, because there's no JIT to fall back on. It can't
know which of these methods will ever run, so it precompiles a lot of code that never does. And the
larger the app, the worse it gets: more code, more generic types, more instantiations of them.

CoreCLR + R2R doesn't have this problem, because it can precompile only what runs and leave the rest
to the JIT, or to the interpreter on iOS. The open question was whether it can match NativeAOT's
startup time.

## Results

This is what we ship on each platform. All CoreCLR builds use composite R2R (one native image for all
assemblies) and a startup profile:

| Platform | Runtime | R2R |
|---|---|---|
| Android | CoreCLR | partial: only the methods the startup profile lists |
| iOS | CoreCLR | full: iOS has no JIT, see [iOS](#ios-full-r2r-not-partial) |
| Windows | CoreCLR | partial |
| macOS | CoreCLR | partial |

The tables below compare these builds with NativeAOT. The CoreCLR build is the reference (=1.0), and
the factor after the NativeAOT number shows how many times better (↑) or worse (↓) it is.

### Startup

| Startup time | CoreCLR + R2R | NativeAOT |
|---|---|---|
| Android emulator | <span style="white-space: nowrap;">1286 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">1404 ms <span style="background: rgb(50,187,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.09×</span></span> |
| Galaxy S26 Ultra | <span style="white-space: nowrap;">651 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">626 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.04×</span></span> |
| iPhone 13 Pro | <span style="white-space: nowrap;">765 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">857 ms <span style="background: rgb(55,184,91); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.1×</span></span> |

These are cold starts. The emulator difference is within the noise. We didn't measure NativeAOT
startup on Windows and macOS.

On the iPhone, partial R2R starts slower than the full R2R build we ship: iOS has no JIT, so every
method the startup profile misses runs in the interpreter (see [iOS](#ios-full-r2r-not-partial)):

| Startup time | Full R2R | Partial R2R |
|---|---|---|
| iPhone 13 Pro | <span style="white-space: nowrap;">**765 ms** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">818 ms <span style="background: rgb(46,189,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.07×</span></span> |

### Size

| Size | CoreCLR + R2R | NativeAOT |
|---|---|---|
| Android, APK | <span style="white-space: nowrap;">**54.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">135.7 MB <span style="background: rgb(204,90,72); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.5×</span></span> |
| Android, main native image (x64) | <span style="white-space: nowrap;">**24.2 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">248.9 MB <span style="background: rgb(136,39,39); color: #fff; padding: 2px 6px; border-radius: 3px;">↓10×</span></span> |
| iOS, app bundle | <span style="white-space: nowrap;">**365 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">542 MB <span style="background: rgb(108,151,85); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.5×</span></span> |
| iOS, main native image | <span style="white-space: nowrap;">**136 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">266 MB <span style="background: rgb(159,118,78); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.0×</span></span> |
| Windows, main native image | <span style="white-space: nowrap;">**15.5 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">244 MiB <span style="background: rgb(104,30,30); color: #fff; padding: 2px 6px; border-radius: 3px;">↓16×</span></span> |

The main native image is the composite R2R image for CoreCLR and the executable for NativeAOT. The
CoreCLR app also ships IL assemblies next to it, so the APK and the bundle are the fair comparison;
the image rows show where the difference comes from. The NativeAOT builds weren't tuned for size, but
we don't expect tuning to close the gap, for the reason described in
[What I expected](#what-i-expected).

Full R2R typically makes the app package 1.3–2.3× larger than partial R2R, and its native image up to
15× larger:

| Size | Partial R2R | Full R2R |
|---|---|---|
| Android, APK | <span style="white-space: nowrap;">**56.0 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">82.9 MB <span style="background: rgb(107,151,85); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.5×</span></span> |
| iOS, app bundle | <span style="white-space: nowrap;">**276 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">365 MB <span style="background: rgb(86,164,87); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.3×</span></span> |
| macOS, zipped app | <span style="white-space: nowrap;">**72.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">164.6 MB <span style="background: rgb(186,101,75); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.3×</span></span> |
| Windows, main native image | <span style="white-space: nowrap;">**15.5 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">234 MB <span style="background: rgb(104,30,30); color: #fff; padding: 2px 6px; border-radius: 3px;">↓15×</span></span> |

### Build time and memory

| Build | CoreCLR + partial R2R | NativeAOT |
|---|---|---|
| Android arm64, build time | <span style="white-space: nowrap;">**2.3 min** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">9.6 min <span style="background: rgb(211,60,60); color: #fff; padding: 2px 6px; border-radius: 3px;">↓4.2×</span></span> |
| Android arm64, compiler's peak memory | <span style="white-space: nowrap;">**1.6 GB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">23.5 GB <span style="background: rgb(108,31,31); color: #fff; padding: 2px 6px; border-radius: 3px;">↓14×</span></span> |
| Windows, publish time | <span style="white-space: nowrap;">**~1 min** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">8–9 min <span style="background: rgb(152,43,43); color: #fff; padding: 2px 6px; border-radius: 3px;">↓8.5×</span></span> |

The compiler is crossgen2 for CoreCLR and ILC for NativeAOT. The Android builds ran on a Ryzen 9
9950X3D with 94 GB of RAM. With partial R2R, crossgen2 itself runs for only ~6 s; the rest is the
Android build. ILC needs 23.5 GB on its own, so the NativeAOT build doesn't fit in RAM on a 16 GB
machine: 32 GB looks like the practical minimum for an app of this size. On a 16 GB M1 Mac mini, the
iOS NativeAOT build fits only with ILC running single-threaded, and takes ~28 minutes.

## Avoiding runtime code generation

Both runtimes need the same thing from a library: no code generated at runtime. What differs is the
cost of a gap:

- **On CoreCLR, a gap costs JIT time.** Every `DynamicMethod` and compiled `Expression` is
  JIT-compiled on first use, and R2R can't precompile it, because it doesn't exist at build time. The
  app starts slower, but works.
- **On NativeAOT, a gap is an exception or a much slower code path.** NativeAOT can't generate code at
  all, so it interprets expression trees instead. Even that works only if every type involved was
  compiled, so every closed generic type involved has to be rooted statically.

So CoreCLR needs this work only for the code that runs at startup and on hot paths, and NativeAOT
needs it everywhere, along with the roots described in [Static roots](#static-roots).

Fusion used to generate a lot of code at runtime: constructor delegates for closed generic types
(compute method functions, RPC calls, serializers), property getters and setters, and `ArgumentList`
invokers, which call a service method with the arguments of an RPC call. A trace of Voxt's startup
on Android found 398 `DynamicMethod`s from Fusion's constructor delegates alone.

What works on both runtimes is precompiled generic code reached through a single `MakeGenericType`
call: a generic class closed over the types at hand, whose code crossgen2 and ILC can compile ahead of
time. Fusion has several kinds of these:

- **Generic instance factories.** A `GenericInstanceFactory<T>` subclass returns a delegate or an
  object that works with `T`, e.g. the invoker of an inbound RPC call that returns `Task<T>`.
  `GenericInstanceCache` creates one factory per closed type and caches what it produces. Fusion
  has 35 of them.
- **Typed factories.** Compute method functions, RPC calls, MessagePack and MemoryPack serializers,
  `CommandContext` and `Completion` are created by typed factories since Fusion 16.1.4, so creating
  one is a virtual call rather than a constructor delegate.
- **Static invokers.** To call a method with an `ArgumentList`, Fusion creates an open-instance
  delegate of the method's exact signature, e.g. `Func<TService, T1, T2, TResult>`, and passes it to
  a generic invoker closed over the same types. Clients and NativeAOT use these in the next Fusion
  release; servers keep `DynamicMethod`s, which are 1.1–1.6× faster per call.

`ActivatorExt.CreateInstance` and Fusion's property getters also use plain reflection until a member
is used often enough to pay for a delegate.

Generic instance factories exist in Fusion mostly because of NativeAOT: with a JIT, emitting code at
runtime does the same with less code. But they pay off on CoreCLR as well, because code that is
precompiled doesn't have to be JIT-compiled at startup.

## CoreCLR + R2R

### Optimizing startup

Initially, CoreCLR + R2R was about 15% slower than NativeAOT on the Android emulator, and almost all
of that difference was JIT: a trace showed 3,846 methods JIT-compiled during startup. After the
changes below, it compiles 433, and the difference is gone.

**1. A fresh startup profile.** R2R can only precompile what it knows will run, and for generic code
it has to be told which instantiations to compile. A startup profile (a `.mibc` file) is that list:
we record a `.nettrace` of a cold start with `dotnet-trace`, convert it with `dotnet-pgo create-mibc`,
and pass it to crossgen2 with `PublishReadyToRunPgoFiles`. A profile goes stale as code changes, so
we re-record it. We record profiles on Android, Windows and iOS, merge them, and every platform
compiles against the union: a merge only adds coverage.

**2. A workaround for a crossgen2 bug.** crossgen2's `.mibc` reader skips an entry whose method doesn't
resolve, and silently drops the entry after it as well
([dotnet/runtime#138631](https://github.com/dotnet/runtime/issues/138631)). A union of profiles from
several platforms has many such entries, so on Android only 14 of 444 fresh startup methods got
compiled. We work around it with a small tool that writes every entry of the merged profile twice.

**3. No code generation at startup**, as described in
[Avoiding runtime code generation](#avoiding-runtime-code-generation). Besides Fusion, it was
Blazor's `DefaultComponentActivator`, which compiles an `Expression` per component type when dynamic
code is supported; the app now has its own activator.

**4. No `AggressiveOptimization`.** crossgen2 never precompiles methods marked with it, so they're
JIT-compiled on every start. Fusion 16.1.8 removed it from seven methods.

**5. No tier-1 rejit during startup.** Tiered compilation counts calls into R2R code too, and compiles
hot methods again at tier 1. Of 1,675 methods JIT-compiled during one Android cold start, ~1,200 were
such promotions. Delaying call counting until startup is over cut the number ~15×:

```xml
<RuntimeHostConfigurationOption Include="System.Runtime.TieredCompilation.CallCountingDelayMs" Value="15000" />
```

`TieredCompilation_CallCounting=0` doesn't do the same thing: it disables counting, so every method is
promoted as soon as the delay expires.

### Partial vs full R2R

Partial R2R is what makes the CoreCLR build small (see the [Size](#size) table): crossgen2 compiles
only the methods the profile lists, and everything else ships as IL and is JIT-compiled if it's ever
called. Where there's a JIT, it costs almost no startup time (on macOS, partial R2R starts in 2.04 s,
full R2R in 2.06 s, and no R2R at all in 2.39 s): both images contain native code for what the
profile says runs at startup, and the code only the full image has is code startup doesn't run. Partial R2R also compiles the exact
generic instantiations the profile names, including value-type ones that a full build can't enumerate
statically.

### Bugs we had to patch

On Android and iOS, CoreCLR + R2R is new in .NET 11, and .NET 11.0.0's crossgen2 has bugs that made
it unusable for us on both. We publish with
[ActualLab.Crossgen2.Patched](https://github.com/ActualLab/ActualLab.Crossgen2.Patched): .NET 11.0.0's
crossgen2 built from the 11.0.0 runtime commit with three upstream fixes, described below, and nothing
else. It's MIT-licensed, and it isn't an official Microsoft build:

```xml
<PackageReference Include="ActualLab.Crossgen2.Patched" Version="11.0.0.2" PrivateAssets="all" />
```

It replaces crossgen2 only while the project's crossgen2 pack is exactly 11.0.0. With any other
version, it warns (`ALCG2001`) and leaves the SDK's crossgen2 in place, so it can't break a later .NET
upgrade. Remove it once a servicing release ships the fixes.

#### Android: phones without LSE atomics

For arm64 Unix targets, .NET 11.0.0's crossgen2 adds `lse` (the ARMv8.1 atomic instructions) to the
baseline instruction set of every R2R image
([dotnet/runtime#137348](https://github.com/dotnet/runtime/issues/137348), and
[dotnet/android#13848](https://github.com/dotnet/android/issues/13848) for Android). On a CPU without
LSE, the runtime rejects the whole image and JIT-compiles everything the app runs, with nothing logged.
Passing `--instruction-set` to crossgen2 doesn't help.

Phones without LSE are the ones whose CPUs have only Cortex-A53/A57/A72/A73-class cores, e.g. the
Snapdragon 662, 665, 680 and 685, and many MediaTek Helio chips. Phones on the Snapdragon 680/685 were
still launching in 2024. To check a phone, run `adb shell grep -m1 Features /proc/cpuinfo`: without
`atomics` in the list, there's no LSE.

We measured the cost on a Galaxy S26 Ultra with LSE turned off by `DOTNET_EnableArm64Atomics=0`, in a
separate series of runs, so the times differ a bit from the [Startup](#startup) table:

| crossgen2 | LSE | JIT-compiled methods | Time to splash removed |
|---|---|---|---|
| Stock 11.0.0 | yes | ~480 | <span style="white-space: nowrap;">0.55 s <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| Stock 11.0.0 | no | 32,000–38,000 | <span style="white-space: nowrap;">1.23–1.41 s <span style="background: rgb(197,94,73); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.2–2.6×</span></span> |
| Patched | yes | ~480 | <span style="white-space: nowrap;">0.54 s <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.02×</span></span> |
| Patched | no | ~1,050 | <span style="white-space: nowrap;">0.57 s <span style="background: rgb(41,192,93); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.04×</span></span> |

So even on a flagship phone, startup nearly triples without the R2R code. A phone that
actually lacks LSE has slow cores, and it's much worse there: one report in the issue shows a 21–23 s
cold start on a Snapdragon 665 phone, against 2.1–2.5 s on a Pixel 8 Pro.

The fix, [dotnet/runtime#137369](https://github.com/dotnet/runtime/pull/137369), is approved but not
merged, and the maintainers expect to include it in a .NET 11 servicing update. Until then, without
the patched crossgen2, NativeAOT, which doesn't depend on LSE, is much faster on these phones.

#### iOS: full R2R, not partial

iOS has no JIT. Everything R2R doesn't compile runs in the interpreter for the life of the process, so
a method the profile misses is slow every time it runs, not just on the first call. This is why partial
R2R starts slower on the iPhone (see [Startup](#startup)), and it would affect the work the app does
after startup too, which we didn't measure. So on iOS we stay on full R2R, even though partial R2R
makes the bundle 89 MB smaller.

Partial R2R on iOS also didn't work with stock crossgen2: opening a chat hung. R2R code and the
interpreter disagree about SIMD there. crossgen2 compiles `AdvSimd.IsSupported` as `true`, while the
interpreter throws `PlatformNotSupportedException` from hardware intrinsics unless the image has R2R
bodies for them. crossgen2 adds these bodies for targets without a JIT, but `--partial` drops them,
because they aren't in the profile. The fixes,
[dotnet/runtime#134030](https://github.com/dotnet/runtime/pull/134030) and
[dotnet/runtime#138183](https://github.com/dotnet/runtime/pull/138183), are merged for .NET 12, and
the patched crossgen2 includes both. Partial R2R on iOS also needs
`PublishReadyToRunStripILBodies=false`, since the interpreter needs the IL of precompiled methods.

#### Windows and macOS

No bugs here. MAUI turns partial composite R2R on by default only on Android, so on these platforms we
turn on composite R2R and pass `--partial` to crossgen2 ourselves.

## NativeAOT

### Static roots

NativeAOT compiles everything ahead of time, and it can only compile what it can see. Anything the app
creates at runtime by reflection (`MakeGenericType`, `Activator.CreateInstance`, a serializer creating
a formatter for a type it meets) must be rooted statically, or it fails at runtime. For an app built
on RPC, that is almost everything: every service method's argument and result types, the RPC call
objects for each of them, their serializers, the formatters of every closed generic type that goes
over the wire, and the converters of every type passed to JavaScript.

This is the real cost of NativeAOT. The following parts of Fusion exist almost solely because of it:

- **Generic instance factories**, described [above](#avoiding-runtime-code-generation), which
  replace runtime code generation with code ILC can compile.
- **`CodeKeeper`**, which roots types in dead branches that ILC must compile but that never run, and
  its keeper extensions for the interception, Commander, RPC and Fusion layers.
- **`KeepCode()` in proxies.** The proxy source generator emits this method into each proxy. For
  every method of the service, it roots the argument and result types, the `ArgumentList` types and
  static invokers, the RPC call types, the invoker factories and the serializers.
- **The serialization roots generator**, which finds every closed generic type an assembly uses in
  signatures, data members and generic method calls, and emits code that creates its MessagePack
  formatter with `new`. MessagePack v4's formatters are generic over `ref struct` buffers, and
  NativeAOT can't close such generics at runtime at all.

See [Native AOT and Trimming](../PartAOT.md) for the details.

Fusion can root only what it knows about, so the app needs its own roots as well. Voxt has
`App.AotHelper`, a ~3,200-line tool that scans the app's assemblies and IL for Blazor components,
compute service APIs, serializable types, the MessagePack formatters and System.Text.Json converters
their type graphs need, the types passed to JavaScript, and the generic types the app closes with
`MakeGenericType`. It writes ~12,000 lines of `CodeKeeper.Keep` calls, and has to be re-run whenever
such a type is added. A library update can require new roots too.

None of this is needed on CoreCLR, where a reflection call just works. And a missing root shows up
only at runtime, on the screen that needs it: to find each one, the app has to be published (8–10
minutes), started and clicked through. The lists below show what that looks like.

### Android

To show the chat list, the NativeAOT build needed fixes for these runtime failures, found one at a
time:

1. `MissingMethodException` for a MAUI Android type that MAUI creates by reflection;
2. stuck on the splash screen: no System.Text.Json converter for `double[]`, a JS interop argument;
3. a "Watch failed" error: a generic factory missing for value-tuple types;
4. sign-in fails: missing metadata for `ArrayConverter<ElementReference[]>`;
5. the chat view crashes: factories missing for ~40 value-type component states, plus a converter for
   `IReadOnlyList<int>`;
6. a missing converter for an enum, which led to writing an IL scanner that finds JS interop argument
   types;
7. Serilog failing to format stack traces, as a side effect of the errors above;
8. onboarding for a new account crashes on `RecordDiffPropertyInfo<bool?, bool>`;
9. the bar of active chats is missing: reading a stored value fails with
   `Cannot instantiate a generic type on a ByRef-like type`. This one took a Fusion release: 16.2.23's
   serialization roots generator also visits the type arguments of generic method calls.

The first builds also wrote an 18.8 GB `.dgml.xml` file from the Android SDK's Java wrapper trimming,
which we had to turn off.

### iOS

iOS runs without dynamic code even on CoreCLR, but it has the interpreter to fall back on, so gaps in
static coverage stay hidden there. The NativeAOT build needed one code fix:
`Class.GetHandle("WKContentView")` becomes a link-time reference to the class under NativeAOT, and
since `WKContentView` is private, linking fails; looking it up with `objc_getClass` at runtime avoids
it. Also note that NativeAOT is used only by `dotnet publish`: `dotnet build` with `PublishAot=true`
silently produces a CoreCLR app with no R2R code, which runs everything in the interpreter.

On iOS, NativeAOT is also the slowest of the three builds we tried, and the largest. It initializes
its runtime sooner, but takes longer to reach the Blazor root component; we haven't investigated why.

### Windows

We don't ship the Windows NativeAOT build; we keep it as a test: if it starts and shows the chat list,
static coverage is complete. It took six publishes and two Fusion releases to get there:

1. **ILC fails:** `C++/CLI is not supported: DirectWriteForwarder.dll`. The `net11.0-windows` target
   made NuGet pick System.Reactive 6.x's Windows build, which references WPF, and NAudio's WinForms
   package added WinForms. Fusion 16.2.17 moved to System.Reactive 7.0, and the app switched to the
   NAudio packages it uses.
2. **The app stops compiling:** without the desktop framework, `Microsoft.Win32.SystemEvents` is
   gone, so it now comes from its own package.
3. **NAudio's COM classes** "will always throw" under NativeAOT, since classic COM interop isn't
   supported there. We skipped it, since this build doesn't need audio.
4. **The chat list doesn't load:** `Cannot instantiate a generic type on a ByRef-like type`, from
   MessagePack v4's formatters. Fusion 16.2.17 added `[assembly: MessagePackGenericFormatter]`, which
   lets the generator precompile an app's generic formatters.
5. **Chats show for a moment, then error screens:** 54 `NotSupportedException`s for
   `EnumFormatterFactory<T>` on enums that appear only in RPC method signatures. Fusion 16.2.19
   precompiles formatters for them too.

## Conclusions

For an app like ours, **CoreCLR + partial composite R2R with a startup profile** is the better option:
about the same startup time as NativeAOT, an APK less than half the size, a build that takes a quarter
of the time and a fraction of the memory, and no static roots for everything the app may instantiate.
Its problems are the bugs of a runtime that's new on Android and iOS, and they have workarounds. I
expect the size gap to grow as the app grows.

NativeAOT is still useful to us, as a benchmark and as a test. As a benchmark, it shows the startup
time an app gets without a JIT. As a test, a NativeAOT build that starts and shows the chat list
confirms that the serialization and reflection code on that path is covered statically, and that
matters on iOS, where there's no JIT either.

If you want to do the same with your app:

- use Fusion 16.1.8 or later, which generates much less code at startup;
- record a startup profile on each platform, merge them, and pass the union to crossgen2 with
  `PublishReadyToRunPgoFiles`; re-record it when the code changes, and write each entry twice to work
  around [the profile reader bug](https://github.com/dotnet/runtime/issues/138631);
- turn on composite R2R and pass `--partial` to crossgen2 on every platform that has a JIT (MAUI
  already does this on Android);
- on .NET 11.0.0, publish with the [patched crossgen2](#bugs-we-had-to-patch) until the fixes ship;
- set `CallCountingDelayMs` to cover your startup;
- trace a cold start to see what's still JIT-compiled.
