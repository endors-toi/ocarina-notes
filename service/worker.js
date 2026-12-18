import { DurableObject } from "cloudflare:workers";

const MAX_BODY = 256 * 1024;
const INSTALL = /^[a-z2-7]{26}$/;
const NONCE = /^[0-9]{1,19}$/;
const DAY = 86400000;

export class Counter extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    const sql = ctx.storage.sql;
    sql.exec("CREATE TABLE IF NOT EXISTS days (day TEXT PRIMARY KEY, writes INTEGER NOT NULL, bytes INTEGER NOT NULL)");
    sql.exec("CREATE TABLE IF NOT EXISTS refusals (day TEXT PRIMARY KEY, budget INTEGER NOT NULL, address INTEGER NOT NULL)");
    sql.exec("CREATE TABLE IF NOT EXISTS addresses (day TEXT NOT NULL, address TEXT NOT NULL, writes INTEGER NOT NULL, PRIMARY KEY (day, address))");
    sql.exec("CREATE TABLE IF NOT EXISTS releases (day TEXT PRIMARY KEY, bytes INTEGER NOT NULL)");
  }

  stored(retention) {
    const sql = this.ctx.storage.sql;
    const cutoff = new Date(Date.now() - retention * DAY).toISOString().slice(0, 10);
    const written = sql.exec("SELECT COALESCE(SUM(bytes), 0) AS b FROM days WHERE day > ?", cutoff).toArray()[0].b;
    const freed = sql.exec("SELECT COALESCE(SUM(bytes), 0) AS b FROM releases WHERE day > ?", cutoff).toArray()[0].b;
    return Math.max(0, written - freed);
  }

  release(bytes) {
    const day = new Date().toISOString().slice(0, 10);
    this.ctx.storage.sql.exec("INSERT INTO releases (day, bytes) VALUES (?, ?) ON CONFLICT(day) DO UPDATE SET bytes = bytes + excluded.bytes", day, bytes);
  }

  take(bytes, address, limits) {
    const sql = this.ctx.storage.sql;
    const day = new Date().toISOString().slice(0, 10);
    const row = sql.exec("SELECT writes, bytes FROM days WHERE day = ?", day).toArray()[0] || { writes: 0, bytes: 0 };
    const mine = sql.exec("SELECT writes FROM addresses WHERE day = ? AND address = ?", day, address).toArray()[0] || { writes: 0 };
    let refused = null;
    if (bytes > 0 && this.stored(limits.retention) + bytes > limits.store) {
      refused = "full";
    } else if (mine.writes + 1 > limits.perAddress) {
      refused = "address";
    } else if (row.writes + 1 > limits.writes || row.bytes + bytes > limits.bytes) {
      refused = "budget";
    }
    if (refused) {
      sql.exec(
        "INSERT INTO refusals (day, budget, address) VALUES (?, ?, ?) ON CONFLICT(day) DO UPDATE SET budget = budget + excluded.budget, address = address + excluded.address",
        day, refused === "address" ? 0 : 1, refused === "address" ? 1 : 0);
      return refused;
    }
    sql.exec(
      "INSERT INTO days (day, writes, bytes) VALUES (?, ?, ?) ON CONFLICT(day) DO UPDATE SET writes = excluded.writes, bytes = excluded.bytes",
      day, row.writes + 1, row.bytes + bytes);
    sql.exec(
      "INSERT INTO addresses (day, address, writes) VALUES (?, ?, 1) ON CONFLICT(day, address) DO UPDATE SET writes = writes + 1",
      day, address);
    const old = new Date(Date.now() - 2 * DAY).toISOString().slice(0, 10);
    sql.exec("DELETE FROM addresses WHERE day < ?", old);
    const kept = new Date(Date.now() - (Math.max(8, limits.retention) + 2) * DAY).toISOString().slice(0, 10);
    sql.exec("DELETE FROM days WHERE day < ?", kept);
    sql.exec("DELETE FROM releases WHERE day < ?", kept);
    const week = new Date(Date.now() - 8 * DAY).toISOString().slice(0, 10);
    sql.exec("DELETE FROM refusals WHERE day < ?", week);
    return "ok";
  }

  stats() {
    const sql = this.ctx.storage.sql;
    const week = new Date(Date.now() - 8 * DAY).toISOString().slice(0, 10);
    const refusals = Object.fromEntries(sql.exec("SELECT day, budget, address FROM refusals").toArray().map((r) => [r.day, r]));
    const days = sql.exec("SELECT day, writes, bytes FROM days WHERE day >= ? ORDER BY day", week).toArray();
    const all = new Set([...days.map((d) => d.day), ...Object.keys(refusals)]);
    return [...all].sort().map((day) => {
      const d = days.find((x) => x.day === day) || { writes: 0, bytes: 0 };
      const r = refusals[day] || { budget: 0, address: 0 };
      return { day, writes: d.writes, bytes: d.bytes, refused_budget: r.budget, refused_address: r.address };
    });
  }
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    try {
      if (url.pathname === "/v1/budget") {
        if (request.method !== "GET") {
          return status(405);
        }
        const counter = budget(env);
        const limit = limits(env);
        return Response.json({ limits: limit, stored: await counter.stored(limit.retention), days: await counter.stats() });
      }
      if (url.pathname !== "/v1/submit" && url.pathname !== "/v1/withdraw") {
        return status(404);
      }
      if (request.method !== "POST") {
        return status(405);
      }
      return url.pathname === "/v1/submit" ? await submit(request, env) : await withdraw(request, env);
    } catch (e) {
      return status(500);
    }
  },
};

function budget(env) {
  return env.COUNTER.get(env.COUNTER.idFromName("store"));
}

function limits(env) {
  return {
    writes: Number(env.WRITES_PER_DAY || "10000"),
    bytes: Number(env.BYTES_PER_DAY || "157286400"),
    perAddress: Number(env.WRITES_PER_ADDRESS || "50"),
    store: Number(env.STORE_BYTES || "8589934592"),
    retention: Number(env.RETENTION_DAYS || "90"),
    difficulty: Number(env.DIFFICULTY || "20"),
  };
}

async function submit(request, env) {
  const declared = Number(request.headers.get("Content-Length") || "0");
  if (declared > MAX_BODY) {
    return status(413);
  }
  const body = new Uint8Array(await request.arrayBuffer());
  if (body.length > MAX_BODY) {
    return status(413);
  }
  if (body.length === 0) {
    return status(400);
  }
  const caller = await check(request, env, body);
  if (caller.refused) {
    return caller.refused;
  }
  const digest = hex(await sha256(body)).slice(0, 16);
  const stamp = new Date().toISOString().replace(/[-:]/g, "").replace(/\.\d+Z$/, "Z");
  await env.STORE.put(`raw/${caller.install}/${stamp}-${digest}.pb`, body, {
    httpMetadata: { contentType: "application/x-protobuf" },
  });
  return status(204);
}

async function withdraw(request, env) {
  const body = new Uint8Array(await request.arrayBuffer());
  if (body.length !== 0) {
    return status(400);
  }
  const caller = await check(request, env, body, true);
  if (caller.refused) {
    return caller.refused;
  }
  const prefix = `raw/${caller.install}/`;
  let cursor, freed = 0;
  do {
    const listed = await env.STORE.list({ prefix, cursor });
    const keys = listed.objects.map((o) => o.key);
    freed += listed.objects.reduce((t, o) => t + o.size, 0);
    if (keys.length > 0) {
      await env.STORE.delete(keys);
    }
    cursor = listed.truncated ? listed.cursor : undefined;
  } while (cursor);
  await budget(env).release(freed);
  await env.STORE.put(`withdrawn/${caller.install}`, new Date().toISOString());
  return status(204);
}

async function check(request, env, body, withdrawing = false) {
  const install = request.headers.get("X-Install") || "";
  const keyText = request.headers.get("X-Key") || "";
  const nonce = request.headers.get("X-Work") || "";
  if (!INSTALL.test(install) || !NONCE.test(nonce)) {
    return { refused: status(400) };
  }
  let key;
  try {
    key = Uint8Array.from(atob(keyText), (c) => c.charCodeAt(0));
  } catch {
    return { refused: status(400) };
  }
  if (key.length !== 32) {
    return { refused: status(400) };
  }
  const limit = limits(env);
  const nonceBytes = new TextEncoder().encode(nonce);
  const joined = new Uint8Array(body.length + nonceBytes.length);
  joined.set(body, 0);
  joined.set(nonceBytes, body.length);
  if (zeros(await sha256(joined)) < limit.difficulty) {
    return { refused: status(400) };
  }
  const day = new Date().toISOString().slice(0, 10);
  const ip = request.headers.get("CF-Connecting-IP") || "unknown";
  const address = hex(await sha256(new TextEncoder().encode(`${day}:${ip}`))).slice(0, 32);
  const taken = await budget(env).take(body.length, address, limit);
  if (taken !== "ok") {
    return { refused: status(taken === "full" ? 507 : 429) };
  }
  const refuse = async (code) => {
    if (body.length > 0) {
      await budget(env).release(body.length);
    }
    return { refused: status(code) };
  };
  const keyHash = hex(await sha256(key));
  const marker = await env.STORE.head(`withdrawn/${install}`);
  if (marker && !withdrawing) {
    return refuse(410);
  }
  const keyName = `keys/${install}`;
  const known = await env.STORE.get(keyName);
  if (known) {
    return (await known.text()) === keyHash ? { install } : refuse(403);
  }
  if (withdrawing) {
    return refuse(403);
  }
  const put = await env.STORE.put(keyName, keyHash, { onlyIf: new Headers({ "If-None-Match": "*" }) });
  if (put) {
    return { install };
  }
  const raced = await env.STORE.get(keyName);
  return raced && (await raced.text()) === keyHash ? { install } : refuse(403);
}

async function sha256(bytes) {
  return new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
}

function zeros(digest) {
  let count = 0;
  for (const b of digest) {
    if (b === 0) {
      count += 8;
      continue;
    }
    return count + Math.clz32(b) - 24;
  }
  return count;
}

function hex(bytes) {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
}

function status(code) {
  return new Response(null, { status: code });
}
