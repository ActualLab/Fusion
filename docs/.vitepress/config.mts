import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { defineConfig, type HeadConfig } from "vitepress";

const hostname = "https://fusion.actuallab.net";
const siteDescription =
  "ActualLab.Fusion is an end-to-end reactivity framework for .NET and TypeScript — " +
  "real-time UI updates, distributed caching, the fastest RPC, MIT-licensed.";

// Reads the pixel size from a JPEG or PNG header, so og:image:width/height match
// a page's own preview image; returns undefined for anything else.
function readImageSize(file: string): { width: number; height: number } | undefined {
  let b: Buffer;
  try {
    b = fs.readFileSync(file);
  } catch {
    return undefined;
  }
  if (b.length >= 24 && b.readUInt32BE(0) === 0x89504e47)
    return { width: b.readUInt32BE(16), height: b.readUInt32BE(20) };
  if (b.length < 4 || b[0] !== 0xff || b[1] !== 0xd8)
    return undefined;
  let i = 2;
  while (i + 9 < b.length) {
    if (b[i] !== 0xff) { i++; continue; }
    const marker = b[i + 1];
    const isSof = marker >= 0xc0 && marker <= 0xcf && marker !== 0xc4 && marker !== 0xc8 && marker !== 0xcc;
    if (isSof)
      return { width: b.readUInt16BE(i + 7), height: b.readUInt16BE(i + 5) };
    i += 2 + b.readUInt16BE(i + 2);
  }
  return undefined;
}

// Pulls the first real paragraph out of a Markdown source file, trimmed to a
// meta-description-sized snippet — so every page gets a unique description
// instead of all 100+ pages sharing the site-wide one.
function deriveDescription(srcDir: string, relativePath: string): string {
  let raw: string;
  try {
    raw = fs.readFileSync(path.join(srcDir, relativePath), "utf-8");
  } catch {
    return "";
  }
  raw = raw.replace(/^---\r?\n[\s\S]*?\r?\n---\r?\n/, "");
  const paragraph: string[] = [];
  for (const line of raw.split(/\r?\n/)) {
    const t = line.trim();
    if (paragraph.length === 0) {
      if (t === "" || /^(?:#|<|```|:::|\||[-*]\s|\d+\.\s)/.test(t))
        continue;
    } else if (t === "" || /^(?:#|```|:::)/.test(t))
      break;
    paragraph.push(t.replace(/^>\s?/, ""));
  }
  const entities: Record<string, string> = {
    amp: "&", lt: "<", gt: ">", quot: "\"", "#39": "'",
    nbsp: " ", ndash: "–", mdash: "—", hellip: "…",
  };
  let text = paragraph.join(" ")
    .replace(/!\[[^\]]*]\([^)]*\)/g, "")
    .replace(/\[([^\]]+)]\([^)]*\)/g, "$1")
    .replace(/`([^`]+)`/g, "$1")
    .replace(/[*_]{1,3}([^*_]+)[*_]{1,3}/g, "$1")
    .replace(/<[^>]+>/g, "")
    .replace(/\\([<>&])/g, "$1")
    .replace(/&(amp|lt|gt|quot|#39|nbsp|ndash|mdash|hellip);/g, (_m, e) => entities[e] ?? "")
    .replace(/\s+/g, " ")
    .trim();
  if (text.length > 160)
    text = text.slice(0, 157).replace(/\s+\S*$/, "") + "…";
  return text;
}

// https://vitepress.dev/reference/site-config
// Lists docs/posts/YYMMDD-title.md files, newest first. The post list on /posts/ comes from
// posts/posts.data.mts, which reads the same files.
function getPostSidebarItems(maxCount: number) {
  const dir = fileURLToPath(new URL("../posts", import.meta.url));
  return fs.readdirSync(dir)
    .filter(name => /^\d{6}-.+\.md$/.test(name))
    .sort()
    .reverse()
    .slice(0, maxCount)
    .map(name => {
      const src = fs.readFileSync(path.join(dir, name), "utf-8");
      const title = /^shortTitle:\s*(.+)$/m.exec(src)?.[1] ?? /^#\s+(.+)$/m.exec(src)?.[1] ?? name;
      return { text: title.trim(), link: `/posts/${name.replace(/\.md$/, "")}` };
    });
}

export default defineConfig({
  lang: "en-US",
  title: "ActualLab.Fusion",
  description: siteDescription,
  head: [
    ["meta", { name: "msvalidate.01", content: "1CE54B5BA968A223C22D8083ACFF0F67" }],
    ["link", { rel: "icon", href: "/favicon.ico" }],
["script", { async: "", src: "https://www.googletagmanager.com/gtag/js?id=G-PX4G7HX4CM" }],
    ["script", {}, `window.dataLayer = window.dataLayer || [];
function gtag(){dataLayer.push(arguments);}
gtag('js', new Date());
gtag('config', 'G-PX4G7HX4CM');`],
  ],
  srcExclude: [
    "AGENTS.md",
    "ExternalLinks0.md",
    "Tasks.md",
    "api-index.md",
    "mdsource",
    "node-modules",
    "outdated",
    "plans",
    "public/**",
    "slides",
    "tasks",
    "to-be-used",
  ],
  ignoreDeadLinks: false,
  appearance: 'dark',
  // Extensionless URLs: /PartF instead of /PartF.html. The host (Cloudflare
  // Pages) serves PartF.html for /PartF and 301s /PartF.html -> /PartF; see
  // scripts/gen-redirects.mjs for the generated legacy redirects.
  cleanUrls: true,
  // Enables real Git-based <lastmod> in sitemap.xml (getLastmod reads the
  // file's last commit date); also adds a "Last updated" line in the footer.
  lastUpdated: true,
  sitemap: {
    hostname,
  },
  transformPageData(pageData, { siteConfig }) {
    if (!pageData.description) {
      const derived = deriveDescription(siteConfig.srcDir, pageData.relativePath);
      if (derived.length >= 40)
        pageData.description = derived;
    }
  },
  transformHead({ pageData, title, description, siteConfig }) {
    // Self-referencing canonical link on the extensionless URL, matching
    // cleanUrls + the sitemap. index.md -> /, Foo.md -> /Foo, a/b.md -> /a/b.
    const pagePath = pageData.relativePath
      .replace(/(^|\/)index\.md$/, "$1")
      .replace(/\.md$/, "");
    const url = `${hostname}/${pagePath}`;
    const desc = description || siteDescription;
    // A page can set its own preview image with `image: /img/...` in its frontmatter.
    const pageImage = pageData.frontmatter.image as string | undefined;
    const image = pageImage
      ? (/^https?:\/\//.test(pageImage) ? pageImage : `${hostname}${pageImage.startsWith("/") ? "" : "/"}${pageImage}`)
      : `${hostname}/og-image.jpg`;
    const imageSize = !pageImage
      ? { width: 1200, height: 630 }
      : /^https?:\/\//.test(pageImage)
        ? undefined
        : readImageSize(path.join(siteConfig.srcDir, "public", pageImage))
          ?? readImageSize(path.join(siteConfig.srcDir, pageImage));
    const head: HeadConfig[] = [
      ["link", { rel: "canonical", href: url }],
      ["meta", { property: "og:type", content: "website" }],
      ["meta", { property: "og:site_name", content: "ActualLab.Fusion" }],
      ["meta", { property: "og:title", content: title }],
      ["meta", { property: "og:description", content: desc }],
      ["meta", { property: "og:url", content: url }],
      ["meta", { property: "og:image", content: image }],
      ...(imageSize
        ? [
            ["meta", { property: "og:image:width", content: String(imageSize.width) }],
            ["meta", { property: "og:image:height", content: String(imageSize.height) }],
          ] satisfies HeadConfig[]
        : []),
      ["meta", { property: "og:locale", content: "en_US" }],
      ["meta", { name: "twitter:card", content: "summary_large_image" }],
      ["meta", { name: "twitter:title", content: title }],
      ["meta", { name: "twitter:description", content: desc }],
      ["meta", { name: "twitter:image", content: image }],
    ];
    if (pageData.relativePath === "index.md")
      head.push(["script", { type: "application/ld+json" }, JSON.stringify({
        "@context": "https://schema.org",
        "@type": "SoftwareApplication",
        name: "ActualLab.Fusion",
        applicationCategory: "DeveloperApplication",
        operatingSystem: "Windows, macOS, Linux",
        description: desc,
        url: `${hostname}/`,
        image,
        license: "https://opensource.org/licenses/MIT",
        isAccessibleForFree: true,
        offers: { "@type": "Offer", price: "0", priceCurrency: "USD" },
        author: {
          "@type": "Organization",
          name: "ActualLab",
          url: "https://github.com/ActualLab",
        },
        sameAs: [
          "https://github.com/ActualLab/Fusion",
          "https://www.nuget.org/packages/ActualLab.Core",
        ],
      })]);
    return head;
  },
  vite: {
    resolve: {
      // Replace VitePress's VPHomeContent with a copy that drops the
      // window-width-derived --vp-offset inline style (see the component for
      // why); removes a benign SSR hydration style mismatch on the home page.
      alias: [
        {
          find: /^.*\/VPHomeContent\.vue$/,
          replacement: fileURLToPath(new URL("./theme/CustomHomeContent.vue", import.meta.url)),
        },
      ],
    },
    plugins: [
      {
        // In dev, VitePress's SPA fallback intercepts /slides/<deck>/ before
        // Vite can serve public/slides/<deck>/index.html. Rewrite the URL so
        // the static file is found. Production builds don't need this — the
        // built public/ files take precedence over SPA routes.
        name: "slides-index-rewrite",
        configureServer(server) {
          server.middlewares.use((req, res, next) => {
            if (req.url) {
              // /<root>/<deck> -> /<root>/<deck>/ (redirect for the canonical
              // form so relative URLs resolve correctly).
              const bare = req.url.match(/^(\/(?:slides|slides-old)\/[^/?#]+)(\?[^#]*)?(#.*)?$/);
              if (bare) {
                res.statusCode = 301;
                res.setHeader("Location", bare[1] + "/" + (bare[2] ?? "") + (bare[3] ?? ""));
                res.end();
                return;
              }
              // /<root>/<deck>/<route> -> /<root>/<deck>/index.html when the
              // last segment has no file extension. Assets such as
              // /<root>/<deck>/assets/foo.js fall through to static serving.
              const m = req.url.match(/^(\/(?:slides|slides-old)\/[^/?#]+\/)([^?#]*)(.*)$/);
              if (m) {
                const last = m[2].split("/").pop() ?? "";
                if (last === "" || !last.includes(".")) {
                  req.url = m[1] + "index.html" + m[3];
                }
              }
            }
            next();
          });
        },
      },
    ],
  },
  themeConfig: {
    logo: "/img/Logo128.jpg",
    search: {
      provider: "local",
      options: {
        // Posts are searchable by title only
        _render(src, env, md) {
          const html = md.render(src, env);
          const path = env.relativePath.replaceAll("\\", "/");
          if (!path.startsWith("posts/") || path === "posts/index.md")
            return html;
          // VitePress drops a section with no content, so the title needs a non-empty body
          const title = html.match(/<h1[\s\S]*?<\/h1>/)?.[0];
          return title ? `${title}\n` : "";
        },
      },
    },
    nav: [
      { text: "Samples", link: "https://github.com/ActualLab/Fusion.Samples" },
      { text: "GitHub", link: "https://github.com/ActualLab/Fusion" },
      { text: "Chat", link: "https://voxt.ai/chat/s-1KCdcYy9z2-uJVPKZsbEo" },
      { text: "MCP", link: "/mcp-server" },
    ],
    sidebar: [
      {
        items: [
          { text: "Videos and Slides", link: "/Videos-and-Slides" },
          {
            text: "1. Compute Services, Computed<T>, and States",
            link: "/PartF",
            collapsed: true,
            items: [
              { text: "Computed<T>", link: "/PartF-C" },
              { text: "ComputedOptions", link: "/PartF-CO" },
              { text: "States", link: "/PartF-ST" },
              { text: "Memory Management", link: "/PartF-MM" },
              { text: "Server-Side Performance", link: "/PartF-SS" },
              { text: "Diagrams", link: "/PartF-D" },
              { text: "Cheat Sheet", link: "/PartF-CS" },
            ],
          },
          {
            text: "2. ActualLab.Rpc and Distributed Compute Services",
            link: "/PartR",
            collapsed: true,
            items: [
              { text: "Key Concepts", link: "/PartR-CC" },
              { text: "RpcNoWait", link: "/PartR-RpcNoWait" },
              { text: "RpcStream", link: "/PartR-RpcStream" },
              { text: "Server-to-Client Calls", link: "/PartR-ReverseRpc" },
              { text: "Call Routing", link: "/PartR-CallRouting" },
              { text: "Wire Formats", link: "/PartR-Serialization" },
              { text: "System Calls", link: "/PartR-SystemCalls" },
              { text: "HTTP/2 Transport", link: "/PartR-HttpTransport" },
              { text: "Configuration Options", link: "/PartR-CO" },
              { text: "Diagrams", link: "/PartR-D" },
              { text: "Cheat Sheet", link: "/PartR-CS" },
            ],
          },
          {
            text: "3. CommandR: CQRS and Beyond",
            link: "/PartC",
            collapsed: true,
            items: [
              { text: "Command Interfaces", link: "/PartC-CI" },
              { text: "Built-in Handlers", link: "/PartC-BH" },
              { text: "MediatR Comparison", link: "/PartC-MC" },
              { text: "Diagrams", link: "/PartC-D" },
              { text: "Cheat Sheet", link: "/PartC-CS" },
            ],
          },
          {
            text: "4. Real-time UI in Blazor App",
            link: "/PartB",
            collapsed: true,
            items: [
              { text: "Services", link: "/PartB-Services" },
              { text: "UICommander and UIActionTracker", link: "/PartB-UICommander" },
              { text: "Authentication", link: "/PartB-Auth" },
              { text: "Parameter Comparison", link: "/PartB-Parameters" },
              { text: "Diagrams", link: "/PartB-D" },
              { text: "Cheat Sheet", link: "/PartB-CS" },
            ],
          },
          {
            text: "5. Entity Framework Extensions",
            link: "/PartEF",
          },
          {
            text: "6. Operations Framework",
            link: "/PartO",
            collapsed: true,
            items: [
              { text: "Invalidation Modes", link: "/PartO-IM" },
              { text: "Transient Operations", link: "/PartO-TR" },
              { text: "Reprocessing", link: "/PartO-RP" },
              { text: "Events", link: "/PartO-EV" },
              { text: "Log Watchers", link: "/PartO-PR" },
              { text: "Serialization", link: "/PartO-Serialization" },
              { text: "Configuration Options", link: "/PartO-CO" },
              { text: "Diagrams", link: "/PartO-D" },
              { text: "Cheat Sheet", link: "/PartO-CS" },
            ],
          },
          {
            text: "7. ActualLab.Core",
            link: "/PartCore",
            collapsed: true,
            items: [
              { text: "Result and Option", link: "/PartCore-Result" },
              { text: "Time (Moment)", link: "/PartCore-Time" },
              { text: "Transiency Resolvers", link: "/PartCore-Transiency" },
              { text: "(Mutable)PropertyBag", link: "/PartCore-PropertyBag" },
              { text: "AsyncLock and AsyncLockSet", link: "/PartCore-AsyncLock" },
              { text: "AsyncChain", link: "/PartCore-AsyncChain" },
              { text: "WorkerBase", link: "/PartCore-Worker" },
              { text: "Unified Serialization", link: "/PartS" },
            ],
          },
          {
            text: "8. TypeScript Port",
            link: "/PartTS",
            collapsed: true,
            items: [
              { text: "@actuallab/core", link: "/PartTS-Core" },
              { text: "@actuallab/fusion", link: "/PartTS-Fusion" },
              { text: "@actuallab/rpc", link: "/PartTS-Rpc" },
              { text: "@actuallab/fusion-rpc", link: "/PartTS-FusionRpc" },
              { text: "@actuallab/fusion-react", link: "/PartTS-React" },
              { text: "Generated Contracts", link: "/PartTS-Contracts" },
            ],
          },
          { text: "Performance Benchmarks", link: "/Performance" },
          { text: "Changelog", link: "/CHANGELOG" },
        ],
      },
      {
        text: "Advanced Topics",
        items: [
          {
            text: "Cache-Aware API Design",
            link: "/PartAC",
            collapsed: true,
            items: [
              { text: "Pseudo-Dependencies", link: "/PartAC-PM" },
              { text: "Observing Changes", link: "/PartAC-OC" },
              { text: "Persistent Cache", link: "/PartAC-PC" },
            ],
          },
          {
            text: "Authentication in Fusion",
            link: "/PartAA",
            collapsed: true,
            items: [
              { text: "Interfaces & Commands", link: "/PartAA-Interfaces" },
              { text: "Database Services", link: "/PartAA-DB" },
              { text: "Server Components", link: "/PartAA-Server" },
              { text: "Standalone Authentication", link: "/PartAA-X" },
              { text: "Diagrams", link: "/PartAA-D" },
              { text: "Cheat Sheet", link: "/PartAA-CS" },
            ],
          },
          {
            text: "Interceptors and Proxies",
            link: "/PartAP",
            collapsed: true,
            items: [
              { text: "ArgumentList API", link: "/PartAP-AL" },
              { text: "Proxy Generation", link: "/PartAP-PG" },
              { text: "Built-in Interceptors", link: "/PartAP-BI" },
              { text: "Diagrams", link: "/PartAP-D" },
              { text: "Cheat Sheet", link: "/PartAP-CS" },
            ],
          },
          { text: "OpenTelemetry: Metrics and Tracing", link: "/PartOtel" },
          { text: "Sanitization: Secrets in Logs", link: "/PartSan" },
          { text: "Native AOT Support", link: "/PartAOT" },
        ],
      },
      {
        text: "Extras",
        items: [
          {
            text: "Posts",
            link: "/posts/",
            collapsed: false,
            items: [
              ...getPostSidebarItems(5),
              { text: "All Posts", link: "/posts/" },
            ],
          },
          { text: "Glossary", link: "/glossary" },
          { text: "API Index", link: "/api-index-full" },
          { text: "NuGet Packages", link: "/NuGet-Packages" },
          {
            text: "Migration Guide",
            collapsed: true,
            items: [
              { text: "v14 to v15", link: "/Migration/To-v15" },
              { text: "v15 to v16", link: "/Migration/To-v16" },
              { text: "v16.1 to v16.2", link: "/Migration/To-v16.2" },
            ],
          },
          { text: "MCP Server<span class='robot-icon suffix'></span>", link: "/mcp-server" },
          {
            text: "Fusion vs...",
            link: "/ActualLab.Fusion-vs/",
            collapsed: true,
            items: [
              { text: "State Management:" },
              { text: "· Fluxor / Blazor-State", link: "/ActualLab.Fusion-vs/Fluxor" },
              { text: "· MobX / Knockout", link: "/ActualLab.Fusion-vs/MobX" },
              { text: "· Redux / Zustand", link: "/ActualLab.Fusion-vs/Redux" },
              { text: "· Rx.NET", link: "/ActualLab.Fusion-vs/RxNET" },
              { text: "Caching:" },
              { text: "· Redis", link: "/ActualLab.Fusion-vs/Redis" },
              { text: "· IDistributedCache", link: "/ActualLab.Fusion-vs/IDistributedCache" },
              { text: "· HybridCache", link: "/ActualLab.Fusion-vs/HybridCache" },
              { text: "Real-Time Communication:" },
              { text: "· SignalR", link: "/ActualLab.Fusion-vs/SignalR" },
              { text: "· WebSockets", link: "/ActualLab.Fusion-vs/WebSockets" },
              { text: "· gRPC Streaming", link: "/ActualLab.Fusion-vs/gRPC" },
              { text: "· Server-Sent Events", link: "/ActualLab.Fusion-vs/SSE" },
              { text: "API & Data Fetching:" },
              { text: "· GraphQL", link: "/ActualLab.Fusion-vs/GraphQL" },
              { text: "· REST APIs", link: "/ActualLab.Fusion-vs/REST" },
              { text: "Distributed Systems:" },
              { text: "· Orleans", link: "/ActualLab.Fusion-vs/Orleans" },
              { text: "· Akka.NET", link: "/ActualLab.Fusion-vs/AkkaNET" },
              { text: "Architecture Patterns:" },
              { text: "· CQRS + Event Sourcing", link: "/ActualLab.Fusion-vs/CQRS" },
              { text: "· MediatR", link: "/ActualLab.Fusion-vs/MediatR" },
              { text: "· Clean Architecture", link: "/ActualLab.Fusion-vs/CleanArchitecture" },
              { text: "Event-Driven Systems:" },
              { text: "· Message Brokers", link: "/ActualLab.Fusion-vs/MessageBrokers" },
              { text: "Data Access:" },
              { text: "· EF Core Change Tracking", link: "/ActualLab.Fusion-vs/EFCore" },
              { text: "· Firebase / Firestore", link: "/ActualLab.Fusion-vs/Firebase" },
              { text: "UI Frameworks:" },
              { text: "· React + TanStack Query", link: "/ActualLab.Fusion-vs/TanStackQuery" },
              { text: "· LiveView / Phoenix", link: "/ActualLab.Fusion-vs/LiveView" },
            ],
          },
          { text: "Story Behind Fusion", link: "/Story" },
        ],
      },
    ],
    outline: [2, 3],
  },
});
