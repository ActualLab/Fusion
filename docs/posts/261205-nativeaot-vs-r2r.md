---
description: We measured NativeAOT against CoreCLR + ReadyToRun on Voxt, a MAUI Blazor Hybrid app built on Fusion. With startup profiles and partial composite R2R, CoreCLR starts as fast as NativeAOT, ships a 2.3× smaller APK, and doesn't need a long chain of fixes to make the app start at all.
---

# NativeAOT vs CoreCLR + ReadyToRun: Same Startup, a Fraction of the Size

**Published:** 2026-12-05 by Alex Yakunin

> **Disclosure:** I am the author of Fusion, and Voxt (ActualChat) is our app. Claude did most of the
> builds and measurements described here and wrote parts of this post. The numbers come from the
> sessions where this work was done.

[Voxt](https://voxt.ai) is a chat app built on Fusion: a .NET MAUI Blazor Hybrid client for Android,
iOS, Windows and macOS, and a server. Since .NET 11, MAUI has no Mono path: by default, every platform
runs on CoreCLR, and Release builds are precompiled with ReadyToRun (R2R). NativeAOT is the other option
.NET offers, and it's an opt-in build in our app (`UseNativeAot=true`).

This week we compared the two three times:

- **Dec 1–2:** on Android, to decide which one to optimize for startup time;
- **Dec 4–5:** on Windows, where we had to make the NativeAOT build start again after moving to
  [MessagePack v4](261204-messagepack-v4.md) (startup wasn't measured there);
- **Dec 5:** on Android again, on the code after that port, to check that the startup result still
  holds.

The short version:

1. **CoreCLR + R2R starts as fast as NativeAOT**, once it has a good startup profile and nothing at
   startup generates code at runtime. On Android, three A/B runs of the optimized build against
   NativeAOT came out at −23 ms, 0 ms and +118 ms for NativeAOT, out of ~1.25–1.5 s, and none of
   these differences is statistically significant.
2. **It's much smaller.** The Android APK is 56 MB on CoreCLR + partial R2R vs 130 MB on NativeAOT.
   Partial R2R, which compiles only the methods the startup profile lists, is the main reason.
3. **CoreCLR is far less trouble.** Getting a NativeAOT build to show the chat list took a chain of
   fixes in the app and in Fusion, and every failure showed up one screen at a time, at runtime.

### What I expected

I've always assumed that CoreCLR + R2R is the better option for an app like ours, and the reason is
size. It's an inherent problem of NativeAOT, and it's unclear how to address it: NativeAOT has to
compile every method the app can possibly reach, with every generic instantiation it needs, because
there's no JIT to fall back on. It can't know which of these methods will ever run, so it precompiles
a lot of code that never does. And the larger the app, the worse it gets: more code, more generic
types, more instantiations of them.

CoreCLR + R2R doesn't have this problem, because it can precompile only what runs and leave the rest
to the JIT, or to the interpreter on iOS. The open question was whether it can match NativeAOT's startup time, and this week's work
answers it.

## Startup Time

### How we measured

All NativeAOT-vs-CoreCLR startup numbers are from an Android x86_64 emulator (API 36, 4 vCPUs, 6 GB
RAM) on a Ryzen 9 9950X3D, with the app built for `android-x64`. A script alternates the builds,
starts each one cold (the process is new, the OS file cache is warm), and compares medians with a
Mann-Whitney test. The time is measured from Android's `Start proc` log line to the moment the splash
screen is removed.

The first runs were noisy. They became stable after the emulator was pinned to the V-Cache CCD of the
CPU (the same issue as in the [MessagePack v4 post](261204-messagepack-v4.md#top-results-on-ryzen-9-9950x3d)),
given High priority, and restarted before each run.

### Results

Our first run, on Dec 1, had CoreCLR + R2R about 15% slower than NativeAOT: 1580 vs 1344 ms to
"splash removed". We profiled the CoreCLR build and fixed what the traces showed (see
[Optimizing CoreCLR + R2R](#optimizing-coreclr-r2r)), and that removed the difference. These are the
runs after it.

The numbers are median times to "splash removed", in ms, and `n` is the number of starts per build.
CoreCLR + R2R is the reference (=1.0), and the factor after a NativeAOT result shows how many times
faster (↑) or slower (↓) it is, as in the [November 16 post](261116-grpc-bench.md). The last column is
the p-value of the difference:

| Run | CoreCLR + R2R | NativeAOT | p |
|---|---|---|---|
| Android, Dec 2, n=24 | <span style="white-space: nowrap;">1252 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">1229 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.02×</span></span> | 0.29 |
| Android, Dec 2, Fusion 16.1.8, new AVD, n=24 | <span style="white-space: nowrap;">1519 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">1519 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | 0.89 |
| Android, Dec 5, current code, n=24 | <span style="white-space: nowrap;">1286 <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">1404 <span style="background: rgb(50,187,92); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.09×</span></span> | 0.99 |

In the first Dec 2 run, the chat list loaded at 1148 ms on CoreCLR and 1136 ms on NativeAOT. CoreCLR even reached `MarkAppCreated`, one of the app's own startup marks, earlier
than NativeAOT: 821 vs 860 ms.

The Android Dec 5 run used the code with the MessagePack v4 port, after the profiles were re-recorded on it.
Its noise was higher (the interquartile range was ~300 ms for CoreCLR and ~260 ms for NativeAOT), so
the +118 ms is within it. The chat list loaded at 1198 ms on CoreCLR and 1293 ms on NativeAOT.

The app's own trace marks show where each runtime spends its time (Android, Dec 5 run, median ms):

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

- **NativeAOT has no runtime-initialization advantage here.** On Dec 2, both builds spent ~200–220 ms
  before the first managed code ran. In the Android Dec 5 run, NativeAOT was slower until Blazor started. We haven't
  verified why; loading a native library that's ten times larger is a plausible cause.
- **After that, NativeAOT is 15–35 ms faster per phase**, because it doesn't run the JIT. These two
  effects roughly cancel out.
- **The initial 15% difference was JIT.** A trace of the unoptimized CoreCLR build showed 3,846
  methods compiled by the JIT during startup, at 1,649 ms of CPU time summed over all threads. The
  optimized build compiles 433 (153 ms of CPU). The wall-clock gain is smaller than the CPU gain,
  because much of that JIT work ran in parallel with other startup work.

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

## Size

### APK

| Android x64 | CoreCLR + partial R2R | NativeAOT |
|---|---|---|
| APK, Android, Dec 2 | <span style="white-space: nowrap;">**56.1 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">130.5 MB <span style="background: rgb(192,98,74); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.3×</span></span> |
| APK, Android, Dec 5 | <span style="white-space: nowrap;">**57.0 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">139.1 MB <span style="background: rgb(200,92,73); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.4×</span></span> |
| Main native code library, compressed | <span style="white-space: nowrap;">**24.0 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">99.7 MB <span style="background: rgb(212,60,60); color: #fff; padding: 2px 6px; border-radius: 3px;">↓4.2×</span></span> |
| Main native code library, uncompressed | <span style="white-space: nowrap;">**24.2 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">248.9 MB <span style="background: rgb(136,39,39); color: #fff; padding: 2px 6px; border-radius: 3px;">↓10×</span></span> |
| Installed size, estimated | <span style="white-space: nowrap;">**~104 MB** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">~394 MB <span style="background: rgb(220,62,62); color: #fff; padding: 2px 6px; border-radius: 3px;">↓3.8×</span></span> |

The NativeAOT build wasn't tuned for size, so some of that difference could be recovered. But even a
large reduction wouldn't change the order, for the reason described in
[What I expected](#what-i-expected): NativeAOT compiles everything the app can reach, while partial
R2R compiles what the app actually runs at startup and leaves the rest to the JIT. (iOS has no JIT,
so it uses full R2R with the interpreter as a fallback; see
[Where partial R2R doesn't fit](#where-partial-r2r-doesn-t-fit).)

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

On Windows, the NativeAOT `ActualChat.exe` we built on Dec 5 is 244 MiB.

### Where partial R2R doesn't fit

**iOS has no JIT.** Everything R2R doesn't compile runs in the interpreter for the life of the process,
so a profile miss there is permanent. We tried partial R2R on an iPhone anyway (339 → 141 MB bundle,
same startup), and opening a chat hung. iOS stays on full R2R, and its profile serves the opposite
purpose: we record the methods that ran *interpreted* and feed them back to crossgen2. For ~1 MB of
bundle size, that removed 95% of them (2,835 → 140).

## How Much Trouble Each One Is

### CoreCLR + R2R

Everything in [Optimizing CoreCLR + R2R](#optimizing-coreclr-r2r) was performance work. None of it was needed
for the app to *work*: a stale profile or a `DynamicMethod` at startup costs milliseconds, not a crash.
And most of it helps NativeAOT and iOS too: typed factories mean less reflection everywhere.

A CoreCLR build of the Windows app publishes in about a minute.

### NativeAOT on Android (Dec 1–2)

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
7. Serilog failing to format stack traces, as a side effect of the errors above.

Then onboarding for a new account crashed on `RecordDiffPropertyInfo<bool?, bool>`, and that one is
still open. On Dec 5, on the code with the MessagePack v4 port, the build got further: it starts,
signs in and shows the chat list, but the bottom bar of active chats is missing, because reading one
of the app's stored values hits the same `Cannot instantiate a generic type on a ByRef-like type`
error as on Windows (see below). It needs one more root. Each of these is a type that is reached through reflection, and that ILC doesn't see
statically. None of them exists on CoreCLR.

Building wasn't cheap either: ~13 minutes per build, ILC peaking at ~25 GB of RAM, and an 18.8 GB
`.dgml.xml` file written by the Android SDK's Java wrapper trimming, which we had to turn off.

### NativeAOT on Windows (Dec 4–5)

The Windows NativeAOT build is not something we ship: we keep it as a test. iOS runs without dynamic
code too, but it still has an interpreter to fall back on, so gaps in our static coverage (a missing
MessagePack formatter, say) stay hidden there. A NativeAOT build has no fallback, so if it starts and
shows the chat list, the coverage is there.

After the MessagePack v4 port, it took six publishes and two Fusion releases to get there:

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
   generic type on a ByRef-like type`. MessagePack v4 formatters are generic over `ref struct` buffer
   types, and NativeAOT can't close such generics at runtime. Fusion 16.2.17 added
   `[assembly: MessagePackGenericFormatter]`, which declares an app's generic formatters so the
   generator can precompile them.
5. **Chats show for a moment, then error screens:** 54 `NotSupportedException`s, all for
   `EnumFormatterFactory<T>` on enums that appear only in RPC method signatures. Fusion 16.2.19
   precompiles formatters for them too.

Each NativeAOT publish took 8–9 minutes, most of it in ILC, which used 8–10 GB of RAM. The resulting
executable is 244 MiB, and the app's working set after start was ~550 MB.

### The cost that stays

Making a NativeAOT build work once isn't the end of it. Every type that's reached through reflection
has to be kept explicitly, and Voxt has a generator that scans its assemblies for Blazor components,
compute service interfaces and serializable types, and writes thousands of `CodeKeeper.Keep(...)`
calls for them. It has to be re-run whenever such a type is added, and a library update can require
new keeps: Fusion 16.1.4's typed factories changed what NativeAOT apps have to root on the day they
were released.

## Conclusions

For an app like ours, **CoreCLR + partial composite R2R with a startup profile** is the better
option: the same startup time as NativeAOT, an APK less than half the size, and a build that fails
only in the ways the rest of .NET does. This is what I expected, and on Dec 1, after the first
Android measurements, I decided to focus on CoreCLR: NativeAOT loses to it on size, its startup gain
is small, and it comes with a lot of restrictions. The size gap will only grow as the app grows.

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
- turn on composite R2R and pass `--partial` to crossgen2 on every platform that has a JIT
  (MAUI already does this on Android);
- set `CallCountingDelayMs` to cover your startup;
- trace a cold start to see what's still JIT-compiled.

### Caveats

- Startup times are from the Android emulator. We haven't run the same A/B on an arm64 phone, or on
  Windows.
- The NativeAOT build wasn't tuned for size.
- On Windows, we measured the NativeAOT executable's size but not the total size of the CoreCLR
  publish folder, so there is no Windows row in the APK table.
