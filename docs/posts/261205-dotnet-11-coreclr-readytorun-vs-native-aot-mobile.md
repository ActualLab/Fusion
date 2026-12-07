---
description: We measured Native AOT against CoreCLR + ReadyToRun on Voxt, a MAUI Blazor Hybrid app built on Fusion. With a startup profile and partial composite R2R, CoreCLR starts as fast as Native AOT, ships a 2.5× smaller APK, builds 4× faster, and doesn't need static roots for everything the app may instantiate at runtime.
---

# .NET 11: CoreCLR + ReadyToRun Beats Native AOT on Mobile

**Published:** 2026-12-05 by Alex Yakunin

> **Disclosure:** I am the author of Fusion, and Voxt (ActualChat) is our app. Claude did most of the
> builds and measurements described here and wrote parts of this post.

[Voxt](https://voxt.ai) is a chat app built on [Fusion](https://github.com/ActualLab/Fusion): a .NET MAUI Blazor Hybrid client for Android,
iOS, Windows and macOS, and a server. In .NET 11, MAUI apps on Android, iOS and Mac Catalyst run on
CoreCLR by default (Mono is still available as an opt-in), and on Android, Release builds are
precompiled with ReadyToRun (R2R) by default. Native AOT is the other option .NET offers, and it's an
opt-in build in our app.

We compared the two on all four platforms. The short version:

1. **CoreCLR + R2R starts about as fast as Native AOT**, once it has a good startup profile and nothing
   at startup generates code at runtime. On a Galaxy S26 Ultra, Native AOT removes the splash screen
   4% sooner; on an iPhone 13 Pro, it's 12% slower. After
   [more startup work](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md), CoreCLR starts 10% faster than Native AOT on the
   Galaxy S26 Ultra.
2. **CoreCLR + R2R is much smaller.** The Android APK is 2.5× smaller, and the iOS app bundle is 1.5×
   smaller.
3. **Native AOT builds take 4× longer and need about 32 GB of RAM.** Its compiler alone uses 23.5 GB to
   build our Android app.
4. **Native AOT's main cost is static roots.** It can't run anything it didn't compile, so everything
   the app may instantiate at runtime has to be rooted statically. For an app built on RPC and
   serialization, that's nearly every type that goes over the wire and all the generic code that
   handles it. Fusion's generic instance factories, `CodeKeeper`, the roots its source generators
   emit, and a 3,200-line tool in our app exist almost solely for this.
5. **CoreCLR's problem is that it's new on Android and iOS.** To make it usable there, we had to ship
   our own crossgen2 build with two upstream fixes and two of our own. With them, it works.

> **Important (Android, .NET 11.0.0):** on arm64 phones without LSE atomics, which are mostly older
> and low-end ones, the runtime rejects the whole R2R image because of a crossgen2 bug, and the app
> JIT-compiles everything at startup. Point 1 holds on these phones only with a patched crossgen2,
> until a .NET 11 servicing release ships the fix. See
> [Android: phones without LSE atomics](#android-phones-without-lse-atomics).

## Results

This is what we ship on each platform. All CoreCLR builds use composite R2R (one native image for all
assemblies) and a startup profile:

| Platform | Runtime | R2R |
|---|---|---|
| Android | CoreCLR | partial: only the methods the startup profile lists |
| iOS | CoreCLR | full: iOS has no JIT, see [iOS](#ios-full-r2r-not-partial) |
| Windows | CoreCLR | partial |
| macOS | CoreCLR | partial |

The tables below compare these builds with Native AOT. The CoreCLR build is the reference (=1.0), and
the factor after the Native AOT number shows how many times better (↑) or worse (↓) it is.

### Startup

| Startup time | CoreCLR + R2R | Native AOT |
|---|---|---|
| Android emulator | <span style="white-space: nowrap;">1286 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">1404 ms <span style="background: rgb(50,187,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.09×</span></span> |
| Galaxy S26 Ultra | <span style="white-space: nowrap;">651 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">626 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.04×</span></span> |
| iPhone 13 Pro | <span style="white-space: nowrap;">765 ms <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">857 ms <span style="background: rgb(55,184,91); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.12×</span></span> |

These are cold starts. The emulator difference is within the noise. We didn't measure Native AOT
startup on Windows and macOS. Newer numbers, measured after more startup work, are right below.

In these builds, only the runtime differs. After that, we kept working on Android startup, and
[Improving CoreCLR + R2R Startup of a Blazor Hybrid App on MAUI](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md) describes what we changed. Most of the
changes help both runtimes. A few help only CoreCLR, e.g. the uncompressed assembly store, which also
makes the APK 6 MB larger. With all of them in, CoreCLR wins on both counts. Both builds are from the
same, later commit:

| Galaxy S26 Ultra, later commit | CoreCLR + R2R | Native AOT |
|---|---|---|
| Time to first screen | <span style="white-space: nowrap;">**480 ms** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">534 ms <span style="background: rgb(54,184,91); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.1×</span></span> |
| APK | <span style="white-space: nowrap;">**61.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">133.4 MB <span style="background: rgb(178,106,76); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.2×</span></span> |

On the iPhone, partial R2R starts slower than the full R2R build we ship: iOS has no JIT, so every
method the startup profile misses runs in the interpreter (see [iOS](#ios-full-r2r-not-partial)):

| Startup time | Full R2R | Partial R2R |
|---|---|---|
| iPhone 13 Pro | <span style="white-space: nowrap;">**765 ms** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">818 ms <span style="background: rgb(46,189,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.07×</span></span> |

### Size

| Size | CoreCLR + R2R | Native AOT |
|---|---|---|
| Android, APK | <span style="white-space: nowrap;">**54.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">135.7 MB <span style="background: rgb(204,90,72); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.5×</span></span> |
| Android, main native image (x64) | <span style="white-space: nowrap;">**24.2 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">248.9 MB <span style="background: rgb(136,39,39); color: #fff; padding: 2px 6px; border-radius: 3px;">↓10×</span></span> |
| iOS, app bundle | <span style="white-space: nowrap;">**365 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">542 MB <span style="background: rgb(108,151,85); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.5×</span></span> |
| iOS, main native image | <span style="white-space: nowrap;">**136 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">266 MB <span style="background: rgb(159,118,78); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.0×</span></span> |
| Windows, main native image | <span style="white-space: nowrap;">**15.5 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">256 MB <span style="background: rgb(104,30,30); color: #fff; padding: 2px 6px; border-radius: 3px;">↓17×</span></span> |

The main native image is the composite R2R image for CoreCLR and the executable for Native AOT. The
CoreCLR app also ships IL assemblies next to it, so the APK and the bundle are the fair comparison;
the image rows show where the difference comes from. The Native AOT builds weren't tuned for size, but
we don't expect tuning to close the gap, for the reason described in
[Why I expected this all along](#why-i-expected-this-all-along).

Full R2R typically makes the app package 1.3–2.3× larger than partial R2R, and its native image up to
15× larger:

| Size | Partial R2R | Full R2R |
|---|---|---|
| Android, APK | <span style="white-space: nowrap;">**54.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">82.9 MB <span style="background: rgb(107,151,85); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.5×</span></span> |
| iOS, app bundle | <span style="white-space: nowrap;">**276 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">365 MB <span style="background: rgb(86,164,87); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.3×</span></span> |
| macOS, zipped app | <span style="white-space: nowrap;">**72.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">164.6 MB <span style="background: rgb(186,101,75); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.3×</span></span> |
| Windows, main native image | <span style="white-space: nowrap;">**15.5 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">234 MB <span style="background: rgb(104,30,30); color: #fff; padding: 2px 6px; border-radius: 3px;">↓15×</span></span> |

### Build time and memory

| Build | CoreCLR + partial R2R | Native AOT |
|---|---|---|
| Android arm64, build time | <span style="white-space: nowrap;">**2.3 min** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">9.6 min <span style="background: rgb(211,60,60); color: #fff; padding: 2px 6px; border-radius: 3px;">↓4.2×</span></span> |
| Android arm64, compiler's peak memory | <span style="white-space: nowrap;">**1.6 GB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">23.5 GB <span style="background: rgb(108,31,31); color: #fff; padding: 2px 6px; border-radius: 3px;">↓14.7×</span></span> |
| Windows, publish time | <span style="white-space: nowrap;">**~1 min** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">8–9 min <span style="background: rgb(152,43,43); color: #fff; padding: 2px 6px; border-radius: 3px;">↓8.5×</span></span> |

The compiler is crossgen2 for CoreCLR and ILC for Native AOT. The Android builds ran on a Ryzen 9
9950X3D with 94 GB of RAM. With partial R2R, crossgen2 itself runs for only ~6 s; the rest is the
Android build. ILC needs 23.5 GB on its own, so the Native AOT build doesn't fit in RAM on a 16 GB
machine: 32 GB looks like the practical minimum for an app of this size. On a 16 GB M1 Mac mini, the
iOS Native AOT build fits only with ILC running single-threaded, and takes ~28 minutes.

## Avoiding runtime code generation

Both runtimes need the same thing from a library: no code generated at runtime. What differs is the
cost of a gap:

- **On CoreCLR, a gap costs JIT time.** Every `DynamicMethod` and compiled `Expression` is
  JIT-compiled on first use, and R2R can't precompile it, because it doesn't exist at build time. The
  app starts slower, but works.
- **On Native AOT, a gap is a runtime error.** Native AOT can't generate code at all, so a
  `DynamicMethod` or `Reflection.Emit` throws, and so does `MakeGenericType` for a generic
  instantiation over value types that it didn't compile. Every such instantiation the app may need
  has to be rooted statically.

So CoreCLR needs this work only for the code that runs at startup and on hot paths, and Native AOT
needs it everywhere, along with the roots described in [Static roots](#static-roots).

If a library needs generated code on Native AOT anyway, expression trees are the only option:
`Expression.Compile` returns a delegate that interprets the tree. It's much slower than a
`DynamicMethod`, and on .NET 8+ it's no faster than plain reflection, so under Native AOT, Fusion calls
constructors and property accessors through reflection instead of building such delegates.

Fusion used to generate a lot of code at runtime, and now it generates almost none on the client.
[Getting rid of runtime code generation](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md#getting-rid-of-runtime-code-generation)
describes how, with code examples. Its generic instance factories exist mostly because of Native AOT:
with a JIT, emitting code at runtime does the same with less code. But they pay off on CoreCLR as well,
because precompiled code doesn't have to be JIT-compiled at startup.

## CoreCLR + R2R

### Optimizing startup

Initially, CoreCLR + R2R was about 15% slower than Native AOT on the Android emulator, and almost all
of that difference was JIT: a trace showed 3,846 methods JIT-compiled during startup. A fresh startup
profile, a fix for a crossgen2 profile reader bug, no code generation at startup, no
`AggressiveOptimization`, and no tier-1 rejit during startup brought it down to 433, and the difference
was gone. [Improving CoreCLR + R2R Startup of a Blazor Hybrid App on MAUI](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md#removing-jit-work-from-startup)
describes each of these changes.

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
crossgen2 built from the 11.0.0 runtime commit with four fixes and nothing else. It's MIT-licensed,
and it isn't an official Microsoft build. The fixes:

| Fix | Affects | Upstream |
|---|---|---|
| [No LSE in the arm64 R2R baseline](#android-phones-without-lse-atomics) | Android and Linux arm64 | [#137369](https://github.com/dotnet/runtime/pull/137369) |
| [Hardware intrinsics kept in partial R2R images](#ios-full-r2r-not-partial) | iOS and other targets without a JIT | [#134030](https://github.com/dotnet/runtime/pull/134030), [#138183](https://github.com/dotnet/runtime/pull/138183) |
| `.mibc` entries after an unresolvable method are no longer dropped ([#138631](https://github.com/dotnet/runtime/issues/138631)) | Every build with a startup profile | Ours |
| Opt-in: precompile `[AggressiveOptimization]` methods | Targets with a JIT | Ours |

The two fixes of our own are described in
[Improving CoreCLR + R2R Startup of a Blazor Hybrid App on MAUI](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md#removing-jit-work-from-startup).
To use the package:

```xml
<PackageReference Include="ActualLab.Crossgen2.Patched" Version="11.0.0.4" PrivateAssets="all" />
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

So even on a flagship phone, startup takes 2.2–2.6× longer without the R2R code. A phone that
actually lacks LSE has slow cores, and it's much worse there: one report in the issue shows a 21–23 s
cold start on a Snapdragon 665 phone, against 2.1–2.5 s on a Pixel 8 Pro.

The fix, [dotnet/runtime#137369](https://github.com/dotnet/runtime/pull/137369), is approved but not
merged, and the maintainers expect to include it in a .NET 11 servicing update. Until then, without
the patched crossgen2, Native AOT, which doesn't depend on LSE, is much faster on these phones.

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

## Native AOT

### Static roots

Native AOT compiles everything ahead of time, and it can only compile what it can see. Anything the app
creates at runtime by reflection (`MakeGenericType`, `Activator.CreateInstance`, a serializer creating
a formatter for a type it meets) must be rooted statically, or it fails at runtime. For an app built
on RPC, that is almost everything: every service method's argument and result types, the RPC call
objects for each of them, their serializers, the formatters of every closed generic type that goes
over the wire, and the converters of every type passed to JavaScript.

This is the real cost of Native AOT. The following parts of Fusion exist almost solely because of it:

- **Generic instance factories**, described in [Getting rid of runtime code generation](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md#generic-instance-factories), which
  replace runtime code generation with code ILC can compile.
- **`CodeKeeper`**, which roots types in dead branches that ILC must compile but that never run, and
  its keeper extensions for the interception, Commander, RPC and Fusion layers.
- **`KeepCode()` in proxies.** The proxy source generator emits this method into each proxy. For
  every method of the service, it roots the argument and result types, the `ArgumentList` types and
  static invokers, the RPC call types, the invoker factories and the serializers.
- **The serialization roots generator**, which finds every closed generic type an assembly uses in
  signatures, data members and generic method calls, and emits code that creates its MessagePack
  formatter with `new`. MessagePack v4's formatters are generic over `ref struct` buffers, and
  Native AOT can't close such generics at runtime at all.

See [Native AOT and Trimming](../PartAOT.md) for the details.

Fusion can root only what it knows about, so the app needs its own roots as well. Voxt has
`App.AotHelper`, a ~3,200-line tool that scans the app's assemblies and IL for Blazor components,
compute service APIs, serializable types, the MessagePack formatters and System.Text.Json converters
their type graphs need, the types passed to JavaScript, and the generic types the app closes with
`MakeGenericType`. It writes ~12,000 lines of `CodeKeeper.Keep` calls. We re-run it before each
release. A library update can require new roots too.

CoreCLR builds use these roots as well, even though CoreCLR doesn't need them: they tell crossgen2
which generic instantiations exist, so the full R2R image on iOS covers more of them. On CoreCLR, a
missing root costs only JIT or interpreter time. On Native AOT, it shows up only at runtime, on the
screen that needs it: to find each one, the app has to be published (8–10
minutes), started and clicked through.

Rooting every type an app uses is hard. Part of the reason is that Blazor itself isn't
AOT-compatible: it creates components and sets their parameters by reflection, and its JS interop
serializes arguments with System.Text.Json's reflection-based path. So the app has to find every
converter that JS interop needs, and everything else Blazor uses at runtime, and make sure Native AOT
compiles it. Each gap shows up as a runtime failure, and finding them one at a time by hand is slow.
Today, Claude or ChatGPT can find them systematically, and most of the work behind
`App.AotHelper` was done this way: it covers far more cases than the ones below.

Here are some of the missing roots the Native AOT build hit on the way to showing the chat list. We
found them on Android, because that's where we tested most, but none of them is specific to Android:

1. no System.Text.Json converter for `double[]`, a JS interop argument;
2. a generic factory missing for value-tuple types;
3. missing metadata for `ArrayConverter<ElementReference[]>`;
4. factories missing for ~40 value-type component states, plus a converter for `IReadOnlyList<int>`;
5. a missing converter for an enum, which led to writing an IL scanner that finds JS interop argument
   types;
6. Serilog failing to format stack traces, as a side effect of the errors above;
7. a missing `RecordDiffPropertyInfo<bool?, bool>` instantiation;
8. `Cannot instantiate a generic type on a ByRef-like type` when reading a stored value. This one took
   a Fusion release: 16.2.23's serialization roots generator also visits the type arguments of
   generic method calls.

Static roots are most of the work, but not all of it: each platform also had a few problems of its
own, described below.

### Android

Native AOT on Android is still marked experimental
([dotnet/runtime#106748](https://github.com/dotnet/runtime/issues/106748)), and these problems were
specific to it:

1. MAUI creates some platform services by reflection (`ResourcesProvider` and
   `FontNamedSizeService` from its Android compatibility layer; Windows has a similar
   `WindowsResourcesProvider`), and its JavaScript bridge and the app's activity, application,
   receivers and services are created from Java through JNI. All of them needed explicit roots.
2. A generic Java peer gets no entry in the Java type map that Native AOT uses on Android. Our passkey
   callback, a generic `Callback<TResponse> : Java.Lang.Object`, had to become non-generic, with a
   `JavaCast` at the call site.
3. Android's Native AOT build runs ILC without ILLink, so the app's main assembly isn't rooted
   automatically, and we root it with `RootMode=All`. The same explicit root breaks the regular ILLink
   build with IL1032, because the Android SDK rewrites root assemblies in its `_FixRootAssembly`
   target (see [dotnet/android#10758](https://github.com/dotnet/android/issues/10758)), so it's set
   for Native AOT only.
4. Until recently, ILC failed on the android-arm64 runtime pack with "Failed to load type
   ``System.ArraySegment`1`` from System.Runtime", a type-forwarding gap
   ([dotnet/sdk#54013](https://github.com/dotnet/sdk/issues/54013)). It compiles now.
5. To trim Java code, the Android SDK makes ILC write its full scan graph to a `.dgml.xml` file in
   Release builds. For Voxt, it's 18 GB, which makes the build much slower and needs that much free
   disk space. It can be turned off only together with Java code trimming.

### iOS

iOS runs without dynamic code even on CoreCLR, but it has the interpreter to fall back on, so gaps in
static coverage stay hidden there. The Native AOT build needed one code fix:
`Class.GetHandle("WKContentView")` becomes a link-time reference to the class under Native AOT, and
since `WKContentView` is private, linking fails; looking it up with `objc_getClass` at runtime avoids
it. Also note that Native AOT is used only by `dotnet publish`: `dotnet build` with `PublishAot=true`
silently produces a CoreCLR app with no R2R code, which runs everything in the interpreter.

On iOS, Native AOT is also the slowest of the three builds we tried, and the largest. It initializes
its runtime sooner, but takes longer to reach the Blazor root component; we haven't investigated why.

### Windows

We don't ship the Windows Native AOT build, and it took a while to make it work:

1. **ILC fails:** `C++/CLI is not supported: DirectWriteForwarder.dll`. The `net11.0-windows` target
   made NuGet pick System.Reactive 6.x's Windows build, which references WPF, and NAudio's WinForms
   package added WinForms. Fusion 16.2.17 moved to System.Reactive 7.0, and the app switched to the
   NAudio packages it uses.
2. **The app stops compiling:** without the desktop framework, `Microsoft.Win32.SystemEvents` is
   gone, so it now comes from its own package.
3. **NAudio's COM classes** "will always throw" under Native AOT, since classic COM interop isn't
   supported there. We skipped it, since this build doesn't need audio.
4. **The chat list doesn't load:** `Cannot instantiate a generic type on a ByRef-like type`, from
   MessagePack v4's formatters. Fusion 16.2.17 added `[assembly: MessagePackGenericFormatter]`, which
   lets the generator precompile an app's generic formatters.
5. **Chats show for a moment, then error screens:** 54 `NotSupportedException`s for
   `EnumFormatterFactory<T>` on enums that appear only in RPC method signatures. Fusion 16.2.19
   precompiles formatters for them too.

## Why I expected this all along

For me, Native AOT has always been an odd choice for a mobile app of any real size, and I've said so
before. Native AOT descends from .NET Native, the AOT toolchain for UWP apps: its ILC
compiler came to .NET Core through the [CoreRT](https://github.com/dotnet/corert)
project and shipped as Native AOT in .NET 7. In 2024, I asked the .NET team about it in
[dotnet/runtime#101466](https://github.com/dotnet/runtime/issues/101466): I didn't see "a single
reason to prefer full AOT (think .NET Native) vs profile-guided AOT for nearly any non-toy mobile app
or desktop app", and I expected most .NET developers to prefer unconstrained .NET with profile-guided
AOT plus a JIT or an interpreter. The answer was that this is unlikely, because in the .NET team's
benchmarks, Native AOT had "very large wins in startup in full AOT that cannot be replicated by R2R".
The benchmarks showed what they showed, but there was no reason to believe CoreCLR couldn't do the
same with ReadyToRun and a good startup profile.

Here's why full AOT doesn't fit a mobile app:

- **The image is huge, and what runs is scattered across it.** Native AOT has to compile every
  method the app can possibly reach, because there's no JIT to fall back on. The code that actually
  runs at startup is a small part of that image, spread all over it, and the whole image still has to
  be downloaded, stored on the device, and mapped into memory.
- **Only a few spots need to be fast.** An app's performance depends on a small set of hot paths.
  Native AOT compiles everything up front, without knowing what will run, just to get those few
  spots precompiled. That costs build time, build memory, and size.
- **JIT-compiling a few hundred methods is cheap.** On the Galaxy S26 Ultra, a startup that
  JIT-compiled about 1,000 methods took 512 ms, and one that JIT-compiled 57 took 506 ms: the
  difference is within noise. Meanwhile, the partial composite R2R image Voxt ships on Android
  (arm64) has ~65K methods (28.6 MB), and the last full one we built had 362.6K (111.4 MB). The
  Native AOT build compiles ~720K methods, 98 MB of machine code. So full AOT means precompiling
  hundreds of thousands of methods to avoid JIT-compiling a few hundred, and then downloading,
  storing and loading all of that code on every phone.

Generics make full AOT harder in .NET than in Java. Java erases generic type arguments, so one
compiled method serves every instantiation. .NET keeps them: reference types share code, but every
instantiation over a value type is separate native code. A full AOT compiler has to find every such
instantiation statically, and it can't see the ones an app creates at runtime with `MakeGenericType`.

That isn't a Fusion problem: most fast serializers on .NET work this way. MessagePack, MemoryPack
and System.Text.Json all build typed formatters or converters for the types they meet with
`MakeGenericType`, because typed code over value types is what makes them fast. Fusion's RPC uses
the same technique for argument lists and method invokers. Under Native AOT, each of these
instantiations has to be rooted ahead of time, and that's what our [static roots](#static-roots) do.
You can avoid all of this by using slower code, e.g. Newtonsoft.Json over a plain HTTP stack, but then
startup is slow for a different reason: not because of the JIT, but because the code itself is slow.

On .NET 11, the measurements confirm this. With a good startup profile, CoreCLR + R2R starts as fast as
Native AOT, and faster after [more startup work](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md), while the app is 2.5×
smaller and builds 4× faster.

## Conclusions

For an app like ours, **CoreCLR + partial composite R2R with a startup profile** is the better option:
about the same startup time as Native AOT, an APK less than half the size, a build that takes a quarter
of the time and a fraction of the memory, and no static roots for everything the app may instantiate.
Its problems are the bugs of a runtime that's new on Android and iOS, and they have workarounds. I
expect the size gap to grow as the app grows.

Native AOT is still useful to us, as a benchmark and as a test. As a benchmark, it shows the startup
time an app gets without a JIT. As a test, a Native AOT build that starts and shows the chat list
confirms that the serialization and reflection code on that path is covered statically, and that
matters on iOS, where there's no JIT either.

If you want to do the same with your app:

- record a startup profile on each platform, merge them, and pass the union to crossgen2 with
  `PublishReadyToRunPgoFiles`; re-record it when the code changes;
- turn on composite R2R and pass `--partial` to crossgen2 on every platform that has a JIT (MAUI
  already does this on Android);
- on .NET 11.0.0, publish with the [patched crossgen2](#bugs-we-had-to-patch) until the fixes ship;
- set `CallCountingDelayMs` to cover your startup;
- trace a cold start to see what's still JIT-compiled;
- if you use Fusion, upgrade to version 16.2.28 or later: its client
  [can be configured](../PartAOT.md#runtimecodegen-modes) to run without any dynamic code, so it
  runs perfectly on Native AOT.

[Improving CoreCLR + R2R Startup of a Blazor Hybrid App on MAUI](./261206-coreclr-readytorun-startup-blazor-hybrid-maui.md) describes each of these
steps, and what else we did to make Voxt start faster.
