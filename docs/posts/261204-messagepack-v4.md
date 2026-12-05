---
description: Fusion 16.2 moves to MessagePack for C# v4, and the RPC benchmarks now pin the server to the V-Cache CCD. ActualLab.Rpc does 10.2M calls/s and 143M stream items/s on one machine, 6.1M calls/s on a 4-core server in Docker, and MessagePack v4 alone adds up to 17% on calls with structured messages.
---

# MessagePack v4 in Fusion 16.2: RPC Benchmark Update

**Published:** 2026-12-04 by Alex Yakunin

> **Disclosure:** I am the author of ActualLab.Rpc and of `RpcBenchmark`, and Claude ran the benchmarks
> and wrote parts of this post. The code is open source, and every number here can be reproduced with the
> commands in [How to Reproduce](#how-to-reproduce).

[MessagePack for C#](https://github.com/MessagePack-CSharp/MessagePack-CSharp) v4 is out, and
[Fusion 16.2](../CHANGELOG.md) moves to it on every target framework. MessagePack is the default
serialization format of [ActualLab.Rpc](../PartR.md), the RPC library Fusion is built on, so every
RPC call and every stream item goes through it.

v4 is a very significant update focused on performance: its author
[reports](https://github.com/MessagePack-CSharp/MessagePack-CSharp/issues/2316) that it is often almost
twice as fast as v3. The wire format doesn't change, so v16.1 and v16.2 peers talk to each other, and
data stored by v16.1 stays readable. Custom formatters and resolvers have to be ported, though: see
[Migrating from v16.1 to v16.2](../Migration/To-v16.2.md).

I re-ran the RPC benchmarks for this release and changed one thing in how they run: **the server is now
pinned to the CCD of the CPU that has the larger cache**. This finally explains the variance my earlier
results had, and makes the best results reproducible. The sections below show the new numbers and
how much MessagePack v4 adds on its own.

## Top Results on Ryzen 9 9950X3D

The benchmark machine has an AMD Ryzen 9 9950X3D: 16 cores and 32 threads in two CCDs, one with 96 MB of
L3 cache (3D V-Cache) and one with 32 MB. The client and the server run on it as two processes: the
server is pinned to the V-Cache CCD, and the client isn't pinned.

| Calls/s | Sum | GetUser | SayHello |
|---|---|---|---|
| ActualLab.Rpc | <span style="white-space: nowrap;">**10.24M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**8.47M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**5.96M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| gRPC | <span style="white-space: nowrap;">757.67K <span style="background: rgb(107,30,30); color: #fff; padding: 2px 6px; border-radius: 3px;">↓14×</span></span> | <span style="white-space: nowrap;">751.84K <span style="background: rgb(133,38,38); color: #fff; padding: 2px 6px; border-radius: 3px;">↓11×</span></span> | <span style="white-space: nowrap;">714.05K <span style="background: rgb(152,43,43); color: #fff; padding: 2px 6px; border-radius: 3px;">↓8.3×</span></span> |

| Items/s | Stream1 | Stream100 | Stream10K |
|---|---|---|---|
| ActualLab.Rpc | <span style="white-space: nowrap;">**143.27M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**64.94M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**1.30M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| gRPC | <span style="white-space: nowrap;">38.87M <span style="background: rgb(221,63,63); color: #fff; padding: 2px 6px; border-radius: 3px;">↓3.7×</span></span> | <span style="white-space: nowrap;">22.86M <span style="background: rgb(226,76,70); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.8×</span></span> | <span style="white-space: nowrap;">975.06K <span style="background: rgb(77,170,89); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.3×</span></span> |

gRPC results are here solely for the comparison. The factor after a result shows how many times slower
it is than ActualLab.Rpc, as in the [November 16 post](261116-grpc-bench.md). Each number is the best
of three 5-second tries. Both libraries ran with the same load: 12,800 workers for calls, 256 for
streams.

**Why pin the server.** My earlier benchmark results always had a noticeable variance: the same test
could come out 10-20% apart from one run to the next, so I had to run each benchmark several times and
take the best result. This time I finally found the cause: the two CCDs of this CPU. One of them has
three times as much L3 cache as the other, and which one the server's threads land on decides how fast
it runs. Nothing in a default setup controls that, so every run got a different mix.

Pinning the server to the CCD with the larger cache removes this variance: the best results now
repeat within 1-3% from run to run. So these numbers aren't new capabilities of the library; they are
the best results this machine could reach before as well, now measured reliably instead of caught in a
lucky run.

## 4-Core Server in Docker

This is the setup from the [November 16 post](261116-grpc-bench.md): the server container is limited to
4 CPUs, as in [grpc_bench](https://github.com/LesnyRumcajs/grpc_bench), the client container gets 24 CPUs,
and each library runs with the parameters that post used. What changed is pinning:

- the server container is pinned to 4 virtual CPUs of the WSL2 VM Docker runs in (`--cpuset-cpus 0-3`),
  and the host threads that run those virtual CPUs are pinned to 4 separate physical cores of the
  V-Cache CCD;
- the client container runs on the other 24 virtual CPUs, which run on the remaining 24 logical CPUs
  of the host.

| Calls/s | Sum | GetUser | SayHello |
|---|---|---|---|
| ActualLab.Rpc | <span style="white-space: nowrap;">**6.12M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**5.16M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**3.75M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| gRPC | <span style="white-space: nowrap;">759.00K <span style="background: rgb(155,44,44); color: #fff; padding: 2px 6px; border-radius: 3px;">↓8.1×</span></span> | <span style="white-space: nowrap;">730.73K <span style="background: rgb(166,47,47); color: #fff; padding: 2px 6px; border-radius: 3px;">↓7.1×</span></span> | <span style="white-space: nowrap;">687.11K <span style="background: rgb(188,54,54); color: #fff; padding: 2px 6px; border-radius: 3px;">↓5.5×</span></span> |

| Items/s | Stream1 | Stream100 | Stream10K |
|---|---|---|---|
| ActualLab.Rpc | <span style="white-space: nowrap;">**62.41M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**25.83M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">**507.74K** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| gRPC | <span style="white-space: nowrap;">16.31M <span style="background: rgb(219,62,62); color: #fff; padding: 2px 6px; border-radius: 3px;">↓3.8×</span></span> | <span style="white-space: nowrap;">10.54M <span style="background: rgb(208,87,72); color: #fff; padding: 2px 6px; border-radius: 3px;">↓2.5×</span></span> | <span style="white-space: nowrap;">427.61K <span style="background: rgb(75,171,89); color: #fff; padding: 2px 6px; border-radius: 3px;">↓1.2×</span></span> |

Each number is the best of six 5-second tries.

### What MessagePack v4 Adds

To see what MessagePack v4 contributes, I ran ActualLab.Rpc on Fusion 16.1.30 (MessagePack v3) and
Fusion 16.2.1 (MessagePack v4) in the same setup, alternating the two versions:

| Calls/s | Sum | GetUser | SayHello |
|---|---|---|---|
| Fusion 16.1.30 (MessagePack v3) | <span style="white-space: nowrap;">6.09M <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">4.96M <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> | <span style="white-space: nowrap;">3.19M <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">=1.0</span></span> |
| Fusion 16.2.1 (MessagePack v4) | <span style="white-space: nowrap;">6.12M <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.00×</span></span> | <span style="white-space: nowrap;">5.16M <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.04×</span></span> | <span style="white-space: nowrap;">**3.72M** <span style="background: rgb(34,197,94); color: #fff; padding: 2px 6px; border-radius: 3px;">↑1.17×</span></span> |

**The gain grows with the structure of the messages.** `Sum` sends two integers and gets one back, so its
cost is almost all transport. `GetUser` returns a `User` with five fields. `SayHello` sends and
returns an object with nested objects and strings, identical to the one in grpc_bench's `complex_proto`
test, and gains 17%.
Real application contracts are often richer than `SayHello`'s, so the gain there can be larger.

The stream tests show no measurable difference: a stream item is a `long` and a `byte[]`, so there is
almost nothing for the serializer to speed up.

## Important Remarks

### Pinning in Docker

Docker on Windows runs containers in a WSL2 virtual machine, and `--cpuset-cpus` picks the VM's
virtual CPUs, which Windows moves across the host's cores. Each virtual CPU runs on its own thread of
the `vmmemWSL` process, though, and these threads can be pinned with an elevated `SetThreadAffinityMask`.
To find which thread runs which virtual CPU, load one virtual CPU at a time with
`docker run --cpuset-cpus <n>` and watch which thread's CPU time grows. On this machine, virtual CPU `n`
ran on the thread with ID `36608 + 8n`; the IDs change when the VM restarts, and the pinning is lost.

### Loopback Large MTU

Windows has a global setting, "loopback large MTU", that lets TCP traffic over localhost use much
larger packets. Typical workloads with smaller messages do better with it off, but throughput
benchmarks like this one, which push as many bytes as possible through a few connections, benefit from
it. Since the goal here is to show the maximum throughput, the results in the
[Ryzen 9 9950X3D section](#top-results-on-ryzen-9-9950x3d) were measured with it on. `Set-LoopbackMode.ps1` in the Samples repository turns it on and off.

Container traffic in Docker doesn't go through the Windows loopback, so this setting doesn't affect the
Docker results.

## How to Reproduce

`RpcBenchmark` is in the
[Fusion.Samples repository](https://github.com/ActualLab/Fusion.Samples/tree/master/src/RpcBenchmark).
On the host, the server and the client run as separate processes; which CPUs belong to which CCD
depends on the machine (`GetLogicalProcessorInformationEx` lists the L3 cache of each group of logical
processors). On this machine, CPUs 0-15 are the V-Cache CCD:

```powershell
.\Set-LoopbackMode.ps1 enable   # elevated PowerShell
start /affinity FFFF Samples.RpcBenchmark.exe server http://127.0.0.1:22444/
Samples.RpcBenchmark.exe client -b calls -l rpc -w 12800 -cc 200 -n 3 http://127.0.0.1:22444/
Samples.RpcBenchmark.exe client -b streams -l rpc -w 256 -cc 4 -n 3 http://127.0.0.1:22444/
```

In Docker, after pinning the virtual CPU threads as described above:

```
docker run -d --name rpcb_srv --network rpcbench-net --cpuset-cpus 0-3 --cpus 4 rpcbench server http://0.0.0.0:80/
docker run --rm --network rpcbench-net --cpuset-cpus 4-27 --cpus 24 rpcbench client -b calls -l rpc -w 24187 -cc 451 -n 6 http://rpcb_srv
docker run --rm --network rpcbench-net --cpuset-cpus 4-27 --cpus 24 rpcbench client -b streams -l rpc -w 270 -cc 5 -n 6 http://rpcb_srv
```
