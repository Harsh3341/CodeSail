const operations = new Set(["project", "deploy"]);
const loopback = new Set(["127.0.0.1", "localhost", "[::1]"]);

export async function POST(
  request: Request,
  { params }: { params: { operation: string } },
) {
  if (!operations.has(params.operation)) {
    return Response.json({ error: "Not found" }, { status: 404 });
  }

  const host = request.headers.get("host");
  const origin = request.headers.get("origin");
  if (origin && origin !== `http://${host}` && origin !== `https://${host}`) {
    return Response.json({ error: "Invalid origin" }, { status: 403 });
  }

  // Only the local operator console may forward the server-side Azure API key.
  const key = process.env.CODESAIL_API_KEY;
  const localRequest = /^(?:localhost|127\.0\.0\.1|\[::1\])(?::\d{1,5})?$/i.test(host ?? "");
  if (key && (process.env.NODE_ENV !== "development" || !localRequest)) {
    return Response.json({ error: "Use the local operator console" }, { status: 403 });
  }

  if (request.headers.get("content-type")?.split(";")[0] !== "application/json") {
    return Response.json({ error: "Expected JSON" }, { status: 415 });
  }

  try {
    const upstream = new URL(`/${params.operation}`, process.env.CODESAIL_API_URL ?? "http://localhost:9000");
    if (upstream.protocol !== "https:" && !(upstream.protocol === "http:" && loopback.has(upstream.hostname))) {
      throw new Error("The CodeSail API must use HTTPS outside loopback.");
    }

    const headers = new Headers({ "Content-Type": "application/json" });
    if (key) headers.set("Authorization", `Bearer ${key}`);
    const response = await fetch(upstream, {
      method: "POST",
      headers,
      body: await request.text(),
      cache: "no-store",
      redirect: "error",
      signal: AbortSignal.timeout(15_000),
    });

    return new Response(response.body, {
      status: response.status,
      headers: { "Content-Type": response.headers.get("content-type") ?? "application/json", "Cache-Control": "no-store" },
    });
  } catch {
    return Response.json({ error: "CodeSail API unavailable" }, { status: 502 });
  }
}
