const $ = (id) => document.getElementById(id);
const conversationId = crypto.randomUUID();

/** Crea un elemento. El texto nunca se interpreta como HTML. */
function el(tag, props = {}, ...children) {
  const node = Object.assign(document.createElement(tag), props);
  node.append(...children);
  return node;
}

const pretty = (text) => {
  try { return JSON.stringify(JSON.parse(text), null, 2); } catch { return text; }
};

// --- Markdown mínimo: títulos, listas, tablas, citas, negrita, código y enlaces ---

function inline(text) {
  const parts = [];
  const pattern = /\*\*(.+?)\*\*|`([^`]+)`|\[([^\]]+)\]\((https?:\/\/[^\s)]+)\)|(https?:\/\/[^\s<>)]+[^\s<>).,;])/g;
  let last = 0;
  for (const match of text.matchAll(pattern)) {
    parts.push(text.slice(last, match.index));
    const [, bold, code, label, href, url] = match;
    if (bold) parts.push(el("strong", {}, ...inline(bold)));
    else if (code) parts.push(el("code", { textContent: code }));
    else parts.push(el("a", { href: href ?? url, textContent: label ?? url, target: "_blank", rel: "noopener noreferrer" }));
    last = match.index + match[0].length;
  }
  parts.push(text.slice(last));
  return parts;
}

function markdown(text) {
  const root = el("div", { className: "answer" });
  const lines = text.split("\n");
  const take = (start, pattern) => {
    let end = start;
    while (end < lines.length && pattern.test(lines[end])) end++;
    return lines.slice(start, end);
  };
  for (let i = 0; i < lines.length;) {
    const line = lines[i];
    let block;
    if (/^\s*\|/.test(line)) {
      block = take(i, /^\s*\|/);
      const rows = block.filter((row) => !/^[\s|:-]+$/.test(row)).map((row) => row.trim().replace(/^\||\|$/g, "").split("|"));
      const table = el("table", {}, ...rows.map((cells, index) =>
        el("tr", {}, ...cells.map((cell) => el(index ? "td" : "th", {}, ...inline(cell.trim()))))));
      root.append(el("div", { className: "table" }, table));
    } else if (/^\s*([-*]|\d+\.)\s/.test(line)) {
      block = take(i, /^\s*([-*]|\d+\.)\s/);
      root.append(el(/^\s*\d/.test(line) ? "ol" : "ul", {},
        ...block.map((item) => el("li", {}, ...inline(item.replace(/^\s*([-*]|\d+\.)\s+/, ""))))));
    } else if (/^\s*>/.test(line)) {
      block = take(i, /^\s*>/);
      root.append(el("blockquote", {}, ...block.map((item) => el("div", {}, ...inline(item.replace(/^\s*>\s?/, ""))))));
    } else {
      block = [line];
      if (/^#+\s/.test(line)) root.append(el("h3", {}, ...inline(line.replace(/^#+\s+/, ""))));
      else if (line.trim() && !/^-{3,}$/.test(line.trim())) root.append(el("p", {}, ...inline(line)));
    }
    i += block.length;
  }
  return root;
}

// --- Chat ---

let busy = false;

async function ask(question) {
  if (busy || !question.trim()) return;
  busy = true;
  $("composer").querySelector("button").disabled = true;
  $("welcome")?.remove();
  $("question").value = "";
  const log = $("messages");
  const waiting = el("p", { className: "waiting", textContent: "Pensando…" });
  const add = (node) => { log.insertBefore(node, waiting); log.scrollTop = log.scrollHeight; };
  log.append(waiting);
  add(el("div", { className: "user", textContent: question }));

  const steps = new Map();
  const handle = {
    tool_call({ id, title, input }) {
      const step = el("details", {},
        el("summary", { textContent: `${title}…` }),
        el("pre", { textContent: JSON.stringify(input, null, 2) }));
      steps.set(id, step);
      add(step);
    },
    tool_result({ id, text, isError }) {
      const step = steps.get(id);
      step.className = isError ? "failed" : "done";
      const summary = step.querySelector("summary");
      summary.textContent = summary.textContent.replace(/…$/, isError ? " (error)" : "");
      step.append(el("pre", { textContent: pretty(text) }));
    },
    text({ text }) { add(markdown(text)); },
    error({ text }) { add(el("p", { className: "error", role: "alert", textContent: text })); },
    done({ input, output }) {
      const number = new Intl.NumberFormat("es-ES");
      add(el("p", { className: "usage", textContent: `${number.format(input)} tokens de entrada, ${number.format(output)} de salida` }));
    },
  };

  try {
    const response = await fetch("/api/chat", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ conversationId, message: question }),
    });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    let buffer = "";
    for (let chunk; !(chunk = await reader.read()).done;) {
      buffer += chunk.value;
      const lines = buffer.split("\n");
      buffer = lines.pop();
      for (const line of lines) {
        const event = JSON.parse(line);
        handle[event.type](event);
      }
    }
  } catch {
    handle.error({ text: "Se ha perdido la conexión con la demo. Comprueba que sigue arrancada y repite la pregunta." });
  } finally {
    waiting.remove();
    busy = false;
    $("composer").querySelector("button").disabled = false;
    $("question").focus();
  }
}

$("composer").addEventListener("submit", (event) => { event.preventDefault(); ask($("question").value); });
$("question").addEventListener("keydown", (event) => {
  if (event.key === "Enter" && !event.shiftKey && !event.isComposing) { event.preventDefault(); ask($("question").value); }
});
$("examples").addEventListener("click", (event) => {
  if (event.target.matches("button")) ask(event.target.textContent);
});

// --- Explorador de herramientas ---

const samples = {
  ine_select_operation: { queries: "EPA" },
  ine_select_multiple_tables: { operationIds: "EPA", queries: "tasa de paro" },
};
const typeOf = (schema) => [schema.type].flat().find((type) => type !== "null");

function showTool(tool) {
  for (const button of $("picker").children) button.ariaPressed = String(button.value === tool.name);
  const { properties = {}, required = [] } = tool.inputSchema;
  const fields = Object.entries(properties).map(([name, schema]) => el("label", {},
    `${name}${required.includes(name) ? "" : " (opcional)"}`,
    el("small", { textContent: schema.description ?? "" }),
    el("input", {
      name, required: required.includes(name), autocomplete: "off",
      value: samples[tool.name]?.[name] ?? "",
      placeholder: typeOf(schema) === "array" ? "Varios valores separados por punto y coma" : String(schema.default ?? ""),
      inputMode: typeOf(schema) === "integer" ? "numeric" : "text",
    })));
  $("call").replaceChildren(el("p", { textContent: tool.description.replace(/\s+/g, " ") }), ...fields, el("button", { type: "submit", textContent: "Llamar" }));
  $("output").hidden = true;
  $("call").onsubmit = async (event) => {
    event.preventDefault();
    const input = {};
    for (const [name, raw] of new FormData(event.target)) {
      const value = raw.trim();
      if (!value) continue;
      const type = typeOf(properties[name]);
      input[name] = type === "array" ? value.split(";").map((item) => item.trim()).filter(Boolean)
        : type === "integer" ? Number(value) : value;
    }
    const output = $("output");
    output.hidden = false;
    output.className = "";
    output.textContent = "Consultando…";
    try {
      const response = await fetch(`/api/tools/${tool.name}`, {
        method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(input),
      });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const result = await response.json();
      output.className = result.isError ? "error" : "";
      output.textContent = pretty(result.text);
    } catch (error) {
      output.className = "error";
      output.textContent = `No se ha podido llamar a la herramienta (${error.message}).`;
    }
  };
}

for (const button of document.querySelectorAll("nav button")) {
  button.addEventListener("click", () => {
    for (const other of document.querySelectorAll("nav button")) {
      other.ariaPressed = String(other === button);
      $(other.dataset.view).hidden = other !== button;
    }
  });
}

fetch("/api/status").then((response) => response.json()).then(({ server, model, tools }) => {
  $("status").textContent = `${server} · ${tools.length} herramientas · ${model}`;
  const steps = ["ine_select_operation", "ine_select_multiple_tables", "ine_select_multiple_table_groups",
    "ine_select_multiple_values", "ine_select_multiple_table_data"];
  tools.sort((a, b) => steps.indexOf(a.name) - steps.indexOf(b.name));
  $("picker").replaceChildren(...tools.map((tool, index) => el("button", {
    type: "button", value: tool.name, textContent: `${index + 1}. ${tool.title ?? tool.name}`, onclick: () => showTool(tool),
  })));
  showTool(tools[0]);
}).catch(() => { $("status").textContent = "No hay conexión con la demo. Arráncala de nuevo y recarga la página."; });
