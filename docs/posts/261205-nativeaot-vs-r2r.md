---
description: We measured NativeAOT against CoreCLR + ReadyToRun on Voxt, a MAUI Blazor Hybrid app built on Fusion. With startup profiles and partial composite R2R, CoreCLR starts as fast as NativeAOT, ships a 2.4× smaller APK, and doesn't need a long chain of fixes to make the app start at all.
---

# NativeAOT vs CoreCLR + ReadyToRun: Same Startup, a Fraction of the Size

**Published:** 2026-12-05 by Alex Yakunin

> **Disclosure:** I am the author of Fusion, and Voxt (ActualChat) is our app. Claude did most of the
> builds and measurements described here and wrote parts of this post. The numbers come from the
> sessions where this work was done.

[Voxt](https://voxt.ai) is a chat app built on Fusion: a .NET MAUI Blazor Hybrid client for Android,
iOS, Windows and macOS, and a server. In .NET 11, MAUI apps on Android, iOS and Mac Catalyst run on
CoreCLR by default (Mono is still available as an opt-in), and on Android, Release builds are
precompiled with ReadyToRun (R2R) by default. NativeAOT is the other option .NET offers, and it's an
opt-in build in our app (`UseNativeAot=true`).

We recently compared the two: on Android, where we measured startup time, size and build cost, and
on Windows, where we only had to make the NativeAOT build work.

The short version:

1. **CoreCLR + R2R starts as fast as NativeAOT**, once it has a good startup profile and nothing at
   startup generates code at runtime. On the Android emulator, the difference between them isn't
   statistically significant. On a real phone, a Galaxy S26 Ultra, NativeAOT removed the splash
   screen ~25 ms (4%) sooner, out of ~650 ms. On an iPhone, NativeAOT was ~90 ms (12%) slower.
2. **It's much smaller.** The Android APK is 57 MB on CoreCLR + partial R2R vs 139 MB on NativeAOT,
   and the iOS app bundle is 365 MB on CoreCLR + full R2R vs 542 MB on NativeAOT.
   Partial R2R, which compiles only the methods the startup profile lists, is the main reason.
3. **CoreCLR is far less code to maintain.** Making NativeAOT work in a large app is hard: getting
   our build to show the chat list took a chain of fixes in the app and in Fusion, every failure
   showed up one screen at a time, at runtime, and keeping it working requires tooling like the AOT
   helper generator, which exists almost solely because of NativeAOT. A NativeAOT build also takes
   ~4× as long, and its compiler needs ~14× as much memory: 23.5 GB. CoreCLR + R2R has problems of
   its own: on Android and iOS it's new in .NET 11, and working around its bugs took me a fair amount
   of time. But each of these bugs has a workaround, and I expect them to go away as it matures.

> **Important (Android, .NET 11.0.0):** on arm64 phones without LSE atomics, which are mostly older
> and low-end ones, the runtime throws away the whole R2R image because of a crossgen2 bug, and the
> app JIT-compiles everything at startup. Point 1 holds on these phones only with a patched crossgen2,
> until a .NET 11 servicing release ships the fix. NativeAOT isn't affected. See
> [Android phones without LSE atomics](#android-phones-without-lse-atomics).

### What I expected

I've always assumed that CoreCLR + R2R is the better option for an app like ours, and the reason is
size. It's an inherent problem of NativeAOT, and it's unclear how to address it: NativeAOT has to
compile every method the app can possibly reach, with every generic instantiation it needs, because
there's no JIT to fall back on. It can't know which of these methods will ever run, so it precompiles
a lot of code that never does. And the larger the app, the worse it gets: more code, more generic
types, more instantiations of them.

CoreCLR + R2R doesn't have this problem, because it can precompile only what runs and leave the rest
to the JIT, or to the interpreter on iOS. The open question was whether it can match NativeAOT's
startup time.

## Startup Time

### How we measured

Except for the [real phone](#on-a-real-phone) results, all NativeAOT-vs-CoreCLR startup numbers are
from an Android x86_64 emulator (API 36, 4 vCPUs, 6 GB
RAM) on a Ryzen 9 9950X3D, with the app built for `android-x64`. A script alternates the builds,
starts each one cold (the process is new, the OS file cache is warm), and compares medians with a
Mann-Whitney test. The time is measured from Android's `Start proc` log line to the moment the splash
screen is removed.

The first runs were noisy. They became stable after the emulator was pinned to the V-Cache CCD of the
CPU (the same issue as in the [MessagePack v4 post](261204-messagepack-v4.md#top-results-on-ryzen-9-9950x3d)),
given High priority, and restarted before each run.

### Results

Initially, CoreCLR + R2R was about 15% slower than NativeAOT. We profiled the CoreCLR build and fixed
what the traces showed (see [Optimizing CoreCLR + R2R](#optimizing-coreclr-r2r)), and that removed
the difference. These are the results after it.

The numbers are median times to "splash removed", in ms, with 24 starts per build. CoreCLR + R2R is
the reference (=1.0), and the factor after the NativeAOT result shows how many times faster (↑) or
slower (↓) it is, as in the [November 16 post](261116-grpc-bench.md):

| | CoreCLR + R2R | NativeAOT | p |
|---|---|---|---|
| Android emulator | <span style="white-space: nowrap;">1286 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">1404 <span style="background: rgb(50,187,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.09×</span></span> | 0.99 |

The noise in this run was high (the interquartile range was ~300 ms for CoreCLR and ~260 ms for
NativeAOT), so the 118 ms difference is within it, and it isn't statistically significant. The chat
list loaded at 1198 ms on CoreCLR and 1293 ms on NativeAOT.

The app's own trace marks show where each runtime spends its time (median ms):

| Phase | CoreCLR + R2R | NativeAOT |
|---|---|---|
| `MainActivity.OnCreate` | <span style="white-space: nowrap;">122 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">200 <span style="background: rgb(126,139,82); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.6×</span></span> |
| `OnCreate` end → WebView created | <span style="white-space: nowrap;">166 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">143 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.2×</span></span> |
| WebView created → `MarkAppCreated` | <span style="white-space: nowrap;">295 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">360 <span style="background: rgb(71,174,89); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.2×</span></span> |
| `PrepareFirstRender` → `BrowserInfo` | <span style="white-space: nowrap;">139 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">106 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.3×</span></span> |
| `BrowserInfo` → `Loaded` | <span style="white-space: nowrap;">100 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">86 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.2×</span></span> |
| `Loaded` → `ChatListLoaded` | <span style="white-space: nowrap;">66 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">48 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.4×</span></span> |
| `ChatListLoaded` → `Rendered` | <span style="white-space: nowrap;">88 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">100 <span style="background: rgb(58,182,91); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.1×</span></span> |

A few things in this data are worth noting:

- **NativeAOT has no runtime-initialization advantage here.** It was slower until Blazor started. We
  haven't verified why; loading a native library that's ten times larger is a plausible cause.
- **After that, NativeAOT is 15–35 ms faster per phase**, because it doesn't run the JIT. These two
  effects roughly cancel out.
- **The initial 15% difference was JIT.** A trace of the unoptimized CoreCLR build showed 3,846
  methods compiled by the JIT during startup, at 1,649 ms of CPU time summed over all threads. The
  optimized build compiles 433 (153 ms of CPU). The wall-clock gain is smaller than the CPU gain,
  because much of that JIT work ran in parallel with other startup work.

### On a real phone

We also compared both builds on a Galaxy S26 Ultra: arm64 Release builds, with CoreCLR built by the
[patched crossgen2](#android-phones-without-lse-atomics) and a startup profile that includes one
recorded on this phone. Each build got 2 warm-up cold starts that we discarded, then 5 measured ones,
with the app force-stopped before each start. The times are medians in ms from Android's
`Start proc` to each mark, CoreCLR + R2R is the reference again, and p is from an exact Mann-Whitney
test:

| Mark | CoreCLR + R2R | NativeAOT | p |
|---|---|---|---|
| Blazor root component created | <span style="white-space: nowrap;">371 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">399 <span style="background: rgb(48,188,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.08×</span></span> | 0.016 |
| Chat list loaded | <span style="white-space: nowrap;">574 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">583 <span style="background: rgb(37,195,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.02×</span></span> | 0.11 |
| Splash removed | <span style="white-space: nowrap;">651 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">626 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.04×</span></span> | 0.032 |
| First frame (`am start -W`) | <span style="white-space: nowrap;">687 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">664 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.03×</span></span> | 0.032 |

CoreCLR reaches the Blazor root component ~28 ms sooner, and NativeAOT removes the splash screen
~25 ms sooner, so NativeAOT gains its time between these two marks, not in runtime initialization.
By the time the splash is removed, CoreCLR has JIT-compiled ~293 methods, which took ~35 ms. With 5
starts per build, the smallest possible p is 0.008, so these p-values mean the two samples barely
overlap, not that the result is strong. The builds also ran one after another rather than
interleaved, so any drift of the phone between them isn't controlled. So on this phone NativeAOT has
a small edge, while on the emulator the difference wasn't significant: it's small either way, and it
depends on the device.

### Optimizing CoreCLR + R2R

This is what it took to make the CoreCLR build start as fast as NativeAOT. Nothing in the list
below is exotic, but each item had to be found with a trace.

**1. A fresh startup profile.** R2R can only precompile what it knows will run, and for generic code
it has to be told which instantiations to compile. A startup profile (a `.mibc` file) is that list:
we record a `.nettrace` of a cold start with `dotnet-trace`, convert it with `dotnet-pgo create-mibc`,
and pass it to crossgen2 with `PublishReadyToRunPgoFiles`. The profile we had was stale: method names
shift as code changes (a renumbered `<M>d__N` state machine is enough), and its entries stop resolving.

We now record profiles on Android (a cold start and a scripted ~90 s session: messages, recording, a
call, settings), on Windows and on iOS, merge them into one union, and every platform compiles against
the union. A merge only adds coverage, and the overlap between platforms is high: a profile recorded
on the x64 emulator overlapped 93.6% with one recorded on an arm64 phone.

**2. A workaround for a crossgen2 bug.** crossgen2's `.mibc` reader skips an entry whose method doesn't
resolve, and silently drops the entry after it as well. A union of profiles recorded on several
platforms and builds has many such entries, so the merged profile lost most of the fresh startup
methods: on Android, 14 of 444 got compiled. I reported it as
[dotnet/runtime#138631](https://github.com/dotnet/runtime/issues/138631). The workaround is a small
tool that writes every entry of the merged profile twice, so a stale entry takes only its own copy
with it.

**3. No code generation at startup.** A `.mibc` can't cover code that's generated at runtime, and a
JIT-based runtime generates a lot of it: every `DynamicMethod` or compiled `Expression` is JIT-compiled
on first use. NativeAOT never pays this cost, because it can't generate code at all, so the libraries
take a different path there. The traces found three sources:

- **Fusion's constructor delegates.** 398 `DynamicMethod`s, built for closed generic types whose
  constructor runs once (compute method functions, RPC calls, serializers). Fusion 16.1.4 replaced
  most of them with typed generic factories, whose code R2R can precompile, and made
  `ActivatorExt.CreateInstance` use reflection until a constructor is called
  `ConstructorDelegateThreshold` times (128 by default, 512 on Android and iOS). Building a delegate
  costs ~25 µs on a desktop CPU, and a reflection call ~0.2 µs, so the delegate pays off only after
  ~150 calls.
- **Fusion's property getters.** 130 of the first 131 delegates at startup came from Blazor component
  parameter handling. Fusion 16.1.8 returns `LazyGetter` / `LazySetter` from `GetGetter` / `GetSetter`,
  which work the same way.
- **Blazor's `DefaultComponentActivator`**, which compiles an `Expression` per component type, but only
  when dynamic code is supported. The app now has its own activator.

**4. No `AggressiveOptimization`.** crossgen2 never precompiles methods marked with it, so they're
JIT-compiled at startup on every run. Fusion 16.1.8 removed it from seven methods.

**5. No tier-1 rejit during startup.** Tiered compilation counts calls into R2R code too, and promotes
hot methods to tier 1 by compiling them again. Of 1,675 methods the JIT compiled during one Android
cold start, ~1,200 were such promotions. Delaying call counting by 15 seconds cut the number of
methods compiled at startup ~15×, and tier 1 still happens afterwards:

```xml
<RuntimeHostConfigurationOption Include="System.Runtime.TieredCompilation.CallCountingDelayMs" Value="15000" />
```

Note that `TieredCompilation_CallCounting=0` doesn't do the same thing: it disables counting, so every
method is promoted as soon as the delay expires.

The profile refresh alone gave about 40% of the speedup. The rest came from items 2–5.

## Android Phones Without LSE Atomics

All startup numbers above are from an x64 emulator. On real arm64 phones, .NET 11.0.0 has a problem
that the emulator can't show: [dotnet/runtime#137348](https://github.com/dotnet/runtime/issues/137348)
(the Android duplicate is [dotnet/android#13848](https://github.com/dotnet/android/issues/13848)).

**What goes wrong.** For arm64 Unix targets, and Android is one of them, .NET 11.0.0's crossgen2 adds
`lse` (the ARMv8.1 atomic instructions) to the baseline instruction set of every R2R image it produces.
On a CPU without LSE, the runtime then rejects the whole image, our composite image included, and
everything the app runs at startup is JIT-compiled. Nothing is logged, and the assemblies still load
as R2R modules. According to the runtime maintainers in the issue, it isn't supposed to work this way:
LSE is meant to be tracked per method, so a CPU without it should lose only the methods that use it.

Passing `--instruction-set` to crossgen2 doesn't help: the baseline is added anyway, and `-lse` marks
LSE as unsupported, so the image is rejected on phones that do have it. With stock crossgen2, no single
arm64 APK keeps its R2R code on both kinds of phones.

**Which phones.** CPUs built only from Cortex-A53/A57/A72/A73-class cores: Snapdragon 4xx/6xx
(including 662, 665, 680 and 685), MediaTek Helio A22, P22, P35 and G25–G37, Exynos 7884, 7904 and
9611, Kirin 710. That covers phones like the Galaxy A12, A03s and A23 4G, Redmi 9A, 9C, Note 8 and
Note 13 4G, and Moto G30, and phones on the Snapdragon 680/685 were still launching in 2024. CPUs with
only Cortex-A55/A75 or newer cores have LSE. We found no public data on what share of phones in use lack
it. To check a phone, run `adb shell grep -m1 Features /proc/cpuinfo`: without `atomics` in the list,
there's no LSE.

**What it costs.** We measured it on a real phone, a Galaxy S26 Ultra, which has LSE, and simulated a
phone without it
with `DOTNET_EnableArm64Atomics=0`, the same setting the upstream fix's test uses. The build is Voxt's
Release arm64 build with partial composite R2R and the startup profile, with 3 cold starts per row.
"JIT-compiled" is the number of methods `JitInfo` reports when the splash screen is removed, and
"JIT time" is the time those methods took to compile:

| crossgen2 | LSE | JIT-compiled | JIT time | Time to splash removed |
|---|---|---|---|---|
| Stock 11.0.0 | yes | ~480 | ~60 ms | <span style="white-space: nowrap;">0.55 s <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| Stock 11.0.0 | no | 32,143–38,262 | 2.4–3.0 s | <span style="white-space: nowrap;">1.23–1.41 s <span style="background: rgb(197,94,73); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.2–2.6×</span></span> |
| Patched 11.0.0 | yes | ~480 | ~55 ms | <span style="white-space: nowrap;">0.54 s <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.02×</span></span> |
| Patched 11.0.0 | no | ~1,050 | ~125 ms | <span style="white-space: nowrap;">0.57 s <span style="background: rgb(41,192,93); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.04×</span></span> |

So even on a flagship phone, when the R2R code can't be used and everything goes through the JIT,
startup takes 2.2–2.6× as long: it nearly triples. And the
S26 Ultra has fast cores, so the JIT work costs it under a second. A phone that actually lacks LSE has
slow ones, and the same work takes several seconds there: one report in the issue shows a 21–23 s cold
start on a Snapdragon 665 phone, with ~28,000 methods JIT-compiled, against 2.1–2.5 s on a Pixel 8 Pro.

**The fix and the workaround.** The upstream fix,
[dotnet/runtime#137369](https://github.com/dotnet/runtime/pull/137369), removes that one line from
crossgen2. At the time of writing it's approved but not merged, and the maintainers expect to include the fix in
a .NET 11 servicing update, without a version or date yet. Until then, we use
[ActualLab.Crossgen2.Patched](https://github.com/ActualLab/ActualLab.Crossgen2.Patched): .NET 11.0.0's
crossgen2 built from the 11.0.0 runtime commit with that fix applied. Version 11.0.0.2 also includes
two upstream fixes for partial R2R on iOS, described in
[Partial R2R on iOS](#partial-r2r-on-ios), and nothing else. The native JIT
libraries in it are Microsoft's, unchanged. It's MIT-licensed, it isn't an official Microsoft build,
and it has win-x64, linux-x64 and osx-arm64 hosts in one package. Add it to the project you publish
with R2R:

```xml
<PackageReference Include="ActualLab.Crossgen2.Patched" Version="11.0.0.2" PrivateAssets="all" />
```

It replaces crossgen2 only while the project's crossgen2 pack is exactly 11.0.0. With any other
version, it warns (`ALCG2001`) and leaves the SDK's crossgen2 in place, so it can't break a later .NET
upgrade. Remove it once a servicing release ships the fixes. Voxt uses it for its Android and iOS Release builds,
and the app now also logs how many methods were JIT-compiled by the first render: thousands mean the
R2R image was rejected.

**What it means for this post.** The startup comparison above holds on phones with LSE, and on every
phone with the patched crossgen2. On a phone without LSE and stock 11.0.0 crossgen2, CoreCLR + R2R
starts with no precompiled code at all, and NativeAOT, which doesn't depend on LSE, wins by far. I'll
update this section once the fix ships.

## Size

### APK

| Android | CoreCLR + partial R2R | NativeAOT |
|---|---|---|
| APK, arm64 | <span style="white-space: nowrap;">**54.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">135.7 MB <span style="background: rgb(204,90,72); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.5×</span></span> |
| APK, x64 | <span style="white-space: nowrap;">**57.0 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">139.1 MB <span style="background: rgb(200,92,73); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.4×</span></span> |
| x64, main native code library, compressed | <span style="white-space: nowrap;">**24.0 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">99.7 MB <span style="background: rgb(212,60,60); color: #fff; padding: 2px 6px; border-radius: 3px;">↓4.2×</span></span> |
| x64, main native code library, uncompressed | <span style="white-space: nowrap;">**24.2 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">248.9 MB <span style="background: rgb(136,39,39); color: #fff; padding: 2px 6px; border-radius: 3px;">↓10×</span></span> |
| x64, installed size, estimated | <span style="white-space: nowrap;">**~104 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">~394 MB <span style="background: rgb(220,62,62); color: #fff; padding: 2px 6px; border-radius: 3px;">↓3.8×</span></span> |

The NativeAOT build wasn't tuned for size, so some of that difference could be recovered. But even a
large reduction wouldn't change the order, for the reason described in
[What I expected](#what-i-expected): NativeAOT compiles everything the app can reach, while partial
R2R compiles what the app actually runs at startup and leaves the rest to the JIT. iOS has no JIT,
so we stay on full R2R there; see [Partial R2R on iOS](#partial-r2r-on-ios).

### Partial vs full R2R

Partial R2R is what makes the CoreCLR build small. In this mode crossgen2 compiles only the methods
the profile lists; everything else ships as IL and is JIT-compiled if it's ever called. Here is what
it does to the composite R2R image, the single native file crossgen2 produces for all assemblies:

| | Partial R2R | Full R2R |
|---|---|---|
| Android, composite image | <span style="white-space: nowrap;">**18.6 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">111.4 MB <span style="background: rgb(181,52,52); color: #fff; padding: 2px 6px; border-radius: 3px;">↓6.0×</span></span> |
| Android, APK | <span style="white-space: nowrap;">**56.0 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">82.9 MB <span style="background: rgb(107,151,85); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.5×</span></span> |
| Windows, composite image | <span style="white-space: nowrap;">**15.5 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">234 MB <span style="background: rgb(104,30,30); color: #fff; padding: 2px 6px; border-radius: 3px;">↓15×</span></span> |
| macOS, composite image | <span style="white-space: nowrap;">**24 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">245 MB <span style="background: rgb(137,39,39); color: #fff; padding: 2px 6px; border-radius: 3px;">↓10×</span></span> |
| macOS, zipped `.app` | <span style="white-space: nowrap;">**72.7 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">164.6 MB <span style="background: rgb(186,101,75); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.3×</span></span> |

On Android, partial R2R compiles 35,821 methods instead of 362,596.

We measured the startup time of both only on macOS, and the difference is tiny, as expected: both
images contain native code for everything the profile says runs at startup, and the code only the
full image has is code that startup doesn't run. Not precompiling at all is what costs startup time:

| macOS, time to splash removed | Partial R2R | Full R2R | No R2R |
|---|---|---|---|
| Mac mini, 7 launches each | <span style="white-space: nowrap;">**2.04 s** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">2.06 s <span style="background: rgb(36,196,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.01×</span></span> | <span style="white-space: nowrap;">2.39 s <span style="background: rgb(64,178,90); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.2×</span></span> |

Partial R2R also isn't just "full R2R minus some code": the profile names exact
generic instantiations, including value-type ones, that a full build can't enumerate statically and
skips.

On Windows, the NativeAOT `ActualChat.exe` is 244 MiB.

### Partial R2R on iOS

**iOS has no JIT.** Everything R2R doesn't compile runs in the interpreter for the life of the process,
so a profile miss there is permanent. That's why the iOS profile is wider than the Android one: it's
the union of the recorded profiles plus a statically generated list of methods reached through
reflection, ~187k entries in total. Partial R2R compiles 116k methods from it, vs ~476k in a full
build.

These are device Release builds of the same commit on an iPhone 13 Pro, with NativeAOT for
comparison. Startup is the time from process launch to the chat list being loaded, the best of 7 cold
starts, with the three builds measured back to back. Full R2R, which is what we ship on iOS, is the
reference:

| iOS, iPhone 13 Pro | CoreCLR + full R2R | CoreCLR + partial R2R | NativeAOT |
|---|---|---|---|
| App bundle | <span style="white-space: nowrap;">365 MB <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**276 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.3×</span></span> | <span style="white-space: nowrap;">542 MB <span style="background: rgb(108,151,85); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.5×</span></span> |
| Main app code | <span style="white-space: nowrap;">136 MB <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**37 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑3.7×</span></span> | <span style="white-space: nowrap;">266 MB <span style="background: rgb(159,118,78); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.0×</span></span> |
| Time to chat list loaded | <span style="white-space: nowrap;">**765 ms** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">818 ms <span style="background: rgb(46,189,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.07×</span></span> | <span style="white-space: nowrap;">857 ms <span style="background: rgb(55,184,91); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.1×</span></span> |

"Main app code" is the composite R2R image for CoreCLR and the executable for NativeAOT.

Partial R2R makes the bundle 89 MB smaller, and startup ~50 ms (7%) slower. The bundle shrinks less
than the main image, because the rest of it (the share extension, which has no profile and stays on
full R2R, web assets and native frameworks) doesn't change. We decided to stay on full R2R on iOS:
besides the slower startup, every method the profile misses runs in the interpreter for the life of
the process, and only startup was measured here, not the work the app does after it. Partial R2R is
still an option for us to try again later.

NativeAOT is the slowest of the three here, ~90 ms (12%) behind full R2R, and its bundle is the
largest: its share extension alone is 221 MB, vs 114 MB on CoreCLR. Our NativeAOT build keeps full
metadata and reflection support, which probably accounts for much of the size, but we haven't
measured that. NativeAOT also initializes its runtime sooner, but then takes longer to reach the
Blazor root component; we haven't investigated why.

Partial R2R on iOS needs two things to work. The SDK's `PublishReadyToRunStripILBodies` replaces the
IL of precompiled methods with throwing stubs, which is fatal when the rest runs in the interpreter,
so it has to be off. And stock .NET 11.0.0 crossgen2 can't produce a working partial image for iOS at
all: the first time we tried partial R2R on an iPhone, opening a chat hung.

**The hang is a crossgen2 bug.** We traced it on the iOS simulator, which also runs only R2R code and
the interpreter. R2R code and the interpreter disagree about SIMD there:

- crossgen2 compiles `AdvSimd.IsSupported` and similar checks as `true`, since AdvSimd is part of the
  arm64 baseline.
- The interpreter doesn't expand these intrinsics. If a method like `AdvSimd.IsSupported` has no R2R
  body, the interpreter answers `false`, and every other hardware intrinsic throws
  `PlatformNotSupportedException`.

crossgen2 knows about this: for targets without a JIT, it adds every hardware-intrinsic method to the
image, so the interpreter always gets R2R's answer. But in .NET 11.0.0, `--partial` drops these
methods, because they aren't in the profile. You can see it without any profile: compiling CoreLib
for the iOS simulator with `--partial` produces 0 methods, while the fixed crossgen2 produces 62 (58
intrinsics and 4 `IsHardwareAccelerated` getters).

In our build, `Utf8Utility.GetPointerToFirstInvalidByte` was precompiled assuming AdvSimd, and called
a vectorized ASCII helper that wasn't in the image. Interpreted, the helper saw no SIMD support and
threw `PlatformNotSupportedException`, so UTF-8 decoding stopped working. The next exception the app
threw needed UTF-8 decoding too, to capture its stack trace, so raising it threw again, and so on:
~77,000 native frames of recursion, the main thread at 100% CPU, the splash screen forever, and no
crash report. Which code hits this first depends on which vectorized helpers the profile happens to
leave out: our partial builds with larger profiles started fine, and one with an older profile hung
at startup. We couldn't rebuild the exact build that hung on the iPhone, so it having the same cause
is our inference from the mechanism, not something we reproduced.

It's fixed upstream by [dotnet/runtime#134030](https://github.com/dotnet/runtime/pull/134030) and
[dotnet/runtime#138183](https://github.com/dotnet/runtime/pull/138183), both merged for .NET 12
Preview 1, not for .NET 11. Version 11.0.0.2 of the
[patched crossgen2](#android-phones-without-lse-atomics) includes both fixes, and the partial
builds above use it. Setting `DOTNET_EnableHWIntrinsic=0` also fixes it, with stock crossgen2: the runtime then
rejects only the R2R methods that depend on SIMD (on a 116k-method image, interpreted methods went
from 1,700 to 2,050), so both sides agree there's no SIMD, at the cost of running vectorized text and
span code interpreted and without SIMD. We verified that one only on the simulator. Full R2R isn't
affected by this bug.

## How Much Trouble Each One Is

### CoreCLR + R2R

Everything in [Optimizing CoreCLR + R2R](#optimizing-coreclr-r2r) was performance work, and none of
it added code we have to maintain: a stale profile or a `DynamicMethod` at startup costs
milliseconds, not a crash. Most of it helps NativeAOT and iOS too: typed factories mean less
reflection everywhere.

The trouble with CoreCLR + R2R is that on Android and iOS it's new in .NET 11, and so are its bugs:
the [LSE bug](#android-phones-without-lse-atomics) on Android, the
[SIMD bug](#partial-r2r-on-ios) in partial images on iOS, and the
[profile reader bug](https://github.com/dotnet/runtime/issues/138631) everywhere. Finding and working
around them took a fair amount of time. But they are bugs in the toolchain, not in the app: each one
has a workaround outside the app's code (a patched crossgen2, a tool that writes each profile entry
twice), and they'll go away as fixes ship.

A CoreCLR build of the Windows app publishes in about a minute.

### NativeAOT on Android

To show the chat list, the NativeAOT build needed fixes for these runtime failures, found one at a
time:

1. `MissingMethodException` for a MAUI Android type that MAUI creates by reflection;
2. stuck on the splash screen: no System.Text.Json converter for `double[]`, a JS interop argument;
3. a "Watch failed" error: a generic factory missing for value-tuple types;
4. sign-in fails: missing metadata for `ArrayConverter<ElementReference[]>`;
5. the chat view crashes: factories missing for ~40 value-type component states, plus a converter for
   `IReadOnlyList<int>`;
6. a missing converter for an enum, which led to writing a new IL scanner that finds JS interop
   argument types;
7. Serilog failing to format stack traces, as a side effect of the errors above;
8. onboarding for a new account crashes on `RecordDiffPropertyInfo<bool?, bool>`;
9. the bar of active chats is missing: reading one of the app's stored values fails with the same
   `Cannot instantiate a generic type on a ByRef-like type` error as on Windows (see below). This one
   took a Fusion release: 16.2.23's serialization-roots generator also visits the type arguments of
   generic method calls, and the app now runs that generator in every client assembly.

After that, the app worked on the emulator: the chat list, the bar of active chats, opening a chat
and the avatar editor, with no exceptions. We haven't re-checked onboarding since.

Each of these failures is a type that is reached through reflection, and that ILC doesn't see
statically. None of them exists on CoreCLR.

Building wasn't cheap either (see [Build time and memory](#build-time-and-memory)), and at first it
also wrote an 18.8 GB `.dgml.xml` file from the Android SDK's Java wrapper trimming, which we had to
turn off.

### NativeAOT on Windows

The Windows NativeAOT build is not something we ship: we keep it as a test. iOS runs without dynamic
code too, but it still has an interpreter to fall back on, so gaps in our static coverage (a missing
MessagePack formatter, say) stay hidden there. A NativeAOT build has no fallback, so if it starts and
shows the chat list, the coverage is there.

It took six publishes and two Fusion releases to get there:

1. **ILC fails:** `C++/CLI is not supported: DirectWriteForwarder.dll`. The `net11.0-windows` target
   made NuGet pick System.Reactive 6.x's Windows build, which references the WPF framework, and
   NAudio's WinForms package added WinForms. Fusion 16.2.17 moved to System.Reactive 7.0, and the app
   switched to the NAudio packages it uses. Fusion's own NativeAOT sample never hit this: it targets
   plain `net11.0`.
2. **The app stops compiling:** without the desktop framework, `Microsoft.Win32.SystemEvents` is
   gone, so it now comes from its own package.
3. **NAudio's COM classes** "will always throw" under NativeAOT, since classic COM interop isn't
   supported there. Fixing it means rewriting the WASAPI interop; we skipped it, since this build
   doesn't need audio.
4. **The app starts, but the chat list doesn't load:** `TypeLoadException: Cannot instantiate a
   generic type on a ByRef-like type`. MessagePack's v4 formatters are generic over `ref struct` buffer
   types, and NativeAOT can't close such generics at runtime. Fusion 16.2.17 added
   `[assembly: MessagePackGenericFormatter]`, which declares an app's generic formatters so the
   generator can precompile them.
5. **Chats show for a moment, then error screens:** 54 `NotSupportedException`s, all for
   `EnumFormatterFactory<T>` on enums that appear only in RPC method signatures. Fusion 16.2.19
   precompiles formatters for them too.

Each NativeAOT publish took 8–9 minutes, most of it in ILC, which used 8–10 GB of RAM. The resulting
executable is 244 MiB, and the app's working set after start was ~550 MB.

### NativeAOT on iOS

The iOS NativeAOT build needed one code fix: `Class.GetHandle("WKContentView")` becomes a link-time
reference to the class under NativeAOT, and since `WKContentView` is a private class, linking fails.
Looking the class up at runtime with `objc_getClass` avoids it. And NativeAOT is used only by
`dotnet publish`: `dotnet build` with `PublishAot=true` silently produces a CoreCLR app with no R2R
code, which runs everything in the interpreter.

### Build time and memory

A NativeAOT build is much slower and needs far more memory. Both builds below are Android arm64
Release builds of the same commit on a Ryzen 9 9950X3D with 94 GB of RAM, with nothing else running.
The app project was built from scratch, and the libraries it references were already built:

| Android arm64 build | CoreCLR + partial R2R | NativeAOT |
|---|---|---|
| Build time | <span style="white-space: nowrap;">**2.3 min** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">9.6 min <span style="background: rgb(211,60,60); color: #fff; padding: 2px 6px; border-radius: 3px;">↓4.2×</span></span> |
| Peak memory of the compiler (crossgen2 / ILC) | <span style="white-space: nowrap;">**1.6 GB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">23.5 GB <span style="background: rgb(108,31,31); color: #fff; padding: 2px 6px; border-radius: 3px;">↓14×</span></span> |

Other builds on the same machine took 9.6–12.5 minutes on NativeAOT and 2.1–3.5 minutes
on CoreCLR. With partial R2R, crossgen2 itself ran for only ~6 s, because it compiles only the methods
in the profile; most of the CoreCLR build time is the rest of the Android build. ILC, on the other
hand, needs 23.5 GB of private memory on its own, so on a 16 GB machine this build won't fit in RAM.
We haven't tried it, but 32 GB looks like the practical minimum for building our app with NativeAOT.

On iOS, we built with NativeAOT on a 16 GB M1 Mac mini with ILC running single-threaded: building
the app and its share extension took ~28 minutes, at a peak of ~10.6 GB.

### The cost that stays

Making a NativeAOT build work once isn't the end of it. Every type that's reached through reflection
has to be kept explicitly, and Voxt has a generator that scans its assemblies for Blazor components,
compute service interfaces and serializable types, and writes thousands of `CodeKeeper.Keep(...)`
calls for them. It has to be re-run whenever such a type is added, and a library update can require
new keeps: Fusion 16.1.4's typed factories changed what NativeAOT apps have to root on the day they
were released.

## Conclusions

For an app like ours, **CoreCLR + partial composite R2R with a startup profile** is the better
option: about the same startup time as NativeAOT, an APK less than half the size, a build that takes
a quarter of the time and a fraction of the memory, and no extra code to keep it working. Its
problems are the bugs of a runtime that's new on mobile, and they have workarounds. This is what I expected, and after the first Android measurements, I decided to focus on
CoreCLR: NativeAOT loses to it on size, its startup gain
is small, and it comes with a lot of restrictions. The size gap will only grow as the app grows.

On Android with .NET 11.0.0, this holds only with the
[patched crossgen2](#android-phones-without-lse-atomics), or once a servicing release fixes the LSE
bug: without it, phones without LSE lose all R2R code at startup.

NativeAOT is still useful to us, though, as a benchmark and as a test. As a benchmark, it shows the
startup time an app gets without a JIT, which is a good target for the CoreCLR build. As a test, a
NativeAOT build that starts proves that serialization and everything else reached through reflection
is covered statically, and that matters on iOS.

If you want to do the same with your app:

- use Fusion 16.1.8 or later, which generates much less code at startup;
- record a startup profile on each platform, merge them, and pass the union to crossgen2 with
  `PublishReadyToRunPgoFiles`; re-record it when the code changes, and if you merge profiles from
  different builds, write each entry twice to work around
  [the crossgen2 bug](https://github.com/dotnet/runtime/issues/138631);
- turn on composite R2R and pass `--partial` to crossgen2 on every platform that has a JIT (MAUI
  already does this on Android); on iOS, weigh the size against the interpreter, as described in
  [Partial R2R on iOS](#partial-r2r-on-ios);
- on Android with .NET 11.0.0, publish with the
  [patched crossgen2](#android-phones-without-lse-atomics) until the LSE fix ships in servicing;
- set `CallCountingDelayMs` to cover your startup;
- trace a cold start to see what's still JIT-compiled.

### Caveats

- The Android phone comparison has only 5 starts per build, on one phone, and the iPhone numbers are
  the best of 7 starts, also on one phone. We haven't measured startup on Windows. The emulator is x64, so it isn't
  affected by the LSE bug.
- The LSE numbers are from a Galaxy S26 Ultra, which has LSE, with LSE turned off by a runtime setting. We haven't
  measured the app on a phone that actually lacks it.
- The NativeAOT build wasn't tuned for size.
- On Windows, we measured the NativeAOT executable's size but not the total size of the CoreCLR
  publish folder, so there is no Windows row in the APK table.
