"use strict";

const $ = (id) => document.getElementById(id);

const 状態 = {
  表定義: [],
  操作定義: [],
  現在の表: null,
  ページ: 1,
  並び: null,
  降順: false,
  履歴位置: 0,
};

// ---------- 共通 ----------

function 利用者情報() {
  return { 利用者: $("利用者").value || "admin", 役割: $("役割").value || "管理者" };
}

function クエリ(追加) {
  const params = new URLSearchParams(利用者情報());
  for (const [key, value] of Object.entries(追加 || {})) {
    if (value !== null && value !== undefined && value !== "") params.set(key, value);
  }
  return params;
}

async function 取得(path, options) {
  const response = await fetch(path, options);
  const text = await response.text();
  let body = null;
  if (text) {
    try { body = JSON.parse(text); } catch { body = text; }
  }
  if (!response.ok) {
    throw new Error((body && body.エラー) || `通信に失敗しました (${response.status})`);
  }
  return body;
}

function 知らせる(message, ok = true) {
  const box = $("通知");
  box.textContent = message;
  box.className = "notice " + (ok ? "ok" : "ng");
  box.hidden = false;
  clearTimeout(知らせる.timer);
  知らせる.timer = setTimeout(() => { box.hidden = true; }, 6000);
}

function 画面切替(名前) {
  $("表画面").hidden = 名前 !== "表";
  $("操作画面").hidden = 名前 !== "操作";
  $("履歴画面").hidden = 名前 !== "履歴";
  $("操作タブ").classList.toggle("active", 名前 === "操作");
  $("履歴タブ").classList.toggle("active", 名前 === "履歴");
  if (名前 !== "表") {
    document.querySelectorAll("#区分一覧 .side-link").forEach((b) => b.classList.remove("active"));
  }
}

// ---------- 起動 ----------

async function 起動() {
  const 役割一覧 = await 取得("/api/役割");
  $("役割").innerHTML = 役割一覧.map((r) => `<option>${r}</option>`).join("");

  const 情報 = await 取得("/api/情報");
  $("情報").textContent =
    `版 ${情報.版}\n記録 ${情報.記録件数} 件 / 操作 ${情報.操作の種類数} 種 / 一覧 ${情報.一覧の種類数} 種`;

  状態.操作定義 = await 取得("/api/操作定義");
  操作選択肢を作る();
  await 表定義を読む();
}

async function 表定義を読む() {
  状態.表定義 = await 取得("/api/表定義?" + クエリ());
  const 区分ごと = {};
  for (const def of 状態.表定義) {
    (区分ごと[def.区分] ||= []).push(def);
  }

  const nav = $("区分一覧");
  nav.innerHTML = "";
  for (const [区分, 一覧] of Object.entries(区分ごと)) {
    const title = document.createElement("h3");
    title.textContent = 区分;
    nav.appendChild(title);
    for (const def of 一覧) {
      const button = document.createElement("button");
      button.className = "side-link";
      button.textContent = def.表題;
      button.dataset.name = def.名前;
      button.onclick = () => 表を開く(def);
      nav.appendChild(button);
    }
  }

  if (状態.現在の表 && !状態.表定義.some((d) => d.名前 === 状態.現在の表.名前)) {
    状態.現在の表 = null;
    $("表題").textContent = "この役割では見られない一覧です。左から選び直してください。";
    $("表見出し").innerHTML = "";
    $("表本体").innerHTML = "";
    $("csvボタン").hidden = true;
  } else if (状態.現在の表) {
    await 表を読み込む();
  }
}

// ---------- 一覧 ----------

function 表を開く(def) {
  状態.現在の表 = def;
  状態.ページ = 1;
  状態.並び = null;
  状態.降順 = false;
  画面切替("表");
  document.querySelectorAll("#区分一覧 .side-link").forEach((b) =>
    b.classList.toggle("active", b.dataset.name === def.名前));

  $("表題").textContent = def.表題;
  $("csvボタン").hidden = false;

  const form = $("絞り込み");
  form.innerHTML = "";
  for (const 項目 of def.絞り込み) {
    const label = document.createElement("label");
    label.textContent = 項目;
    const input = document.createElement("input");
    input.name = 項目;
    input.size = 12;
    if (項目.includes("日")) input.type = "date";
    input.onchange = () => { 状態.ページ = 1; 表を読み込む(); };
    label.appendChild(input);
    form.appendChild(label);
  }
  form.onsubmit = (e) => { e.preventDefault(); 表を読み込む(); };

  表を読み込む();
}

function 絞り込み値() {
  const values = {};
  for (const input of $("絞り込み").querySelectorAll("input")) {
    if (input.value) values[input.name] = input.value;
  }
  return values;
}

async function 表を読み込む() {
  if (!状態.現在の表) return;
  const params = クエリ({
    ...絞り込み値(),
    ページ: 状態.ページ,
    件数: $("件数").value,
    並び: 状態.並び,
    降順: 状態.降順 ? "true" : null,
    検索: $("検索").value,
  });

  let table;
  try {
    table = await 取得(`/api/表/${encodeURIComponent(状態.現在の表.名前)}?${params}`);
  } catch (error) {
    知らせる(error.message, false);
    return;
  }

  const head = $("表見出し");
  head.innerHTML = "";
  for (const 列 of table.列) {
    const th = document.createElement("th");
    th.textContent = 列 + (状態.並び === 列 ? (状態.降順 ? " ▼" : " ▲") : "");
    th.onclick = () => {
      状態.降順 = 状態.並び === 列 ? !状態.降順 : false;
      状態.並び = 列;
      表を読み込む();
    };
    head.appendChild(th);
  }

  const body = $("表本体");
  body.innerHTML = "";
  if (table.行.length === 0) {
    const tr = document.createElement("tr");
    const td = document.createElement("td");
    td.colSpan = Math.max(1, table.列.length);
    td.className = "empty";
    td.textContent = "該当するデータがありません。";
    tr.appendChild(td);
    body.appendChild(tr);
  }

  for (const 行 of table.行) {
    const tr = document.createElement("tr");
    for (const 列 of table.列) {
      const td = document.createElement("td");
      const value = 行[列];
      if (typeof value === "number") {
        td.className = "num";
        td.textContent = value.toLocaleString("ja-JP", { maximumFractionDigits: 4 });
      } else if (typeof value === "boolean") {
        td.className = value && 列.includes("割れ") ? "alert" : (value ? "flag-yes" : "flag-no");
        td.textContent = value ? "はい" : "－";
      } else {
        td.textContent = value === null || value === undefined ? "" : String(value);
      }
      tr.appendChild(td);
    }
    body.appendChild(tr);
  }

  const 件数 = Number($("件数").value);
  const 最終 = Math.max(1, Math.ceil(table.総件数 / 件数));
  $("ページ表示").textContent = `${状態.ページ} / ${最終} ページ（全 ${table.総件数} 件）`;
  $("前ページ").disabled = 状態.ページ <= 1;
  $("次ページ").disabled = 状態.ページ >= 最終;
}

// ---------- 操作 ----------

function 操作選択肢を作る() {
  const select = $("操作選択");
  const 区分ごと = {};
  for (const op of 状態.操作定義) (区分ごと[op.area] ||= []).push(op);

  select.innerHTML = Object.entries(区分ごと)
    .map(([区分, 一覧]) =>
      `<optgroup label="${区分}">` +
      一覧.map((op) => `<option value="${op.name}">${op.label}</option>`).join("") +
      `</optgroup>`)
    .join("");

  select.onchange = 操作入力を作る;
  操作入力を作る();
}

function 入力欄を作る(field, prefix = "") {
  const label = document.createElement("label");
  label.className = "block";
  const span = document.createElement("span");
  span.textContent = field.label;
  if (field.required) span.className = "req";
  label.appendChild(span);

  let input;
  if (field.kind === "選択") {
    input = document.createElement("select");
    if (!field.required) input.appendChild(new Option("", ""));
    for (const option of field.options) input.appendChild(new Option(option, option));
  } else if (field.kind === "真偽") {
    input = document.createElement("select");
    input.appendChild(new Option("いいえ", "false"));
    input.appendChild(new Option("はい", "true"));
  } else {
    input = document.createElement("input");
    if (field.kind === "日付") input.type = "date";
    else if (field.kind === "時刻") input.type = "time";
    else if (field.kind === "整数" || field.kind === "数値") { input.type = "number"; input.step = "any"; }
  }

  input.name = prefix + field.name;
  input.dataset.kind = field.kind;
  label.appendChild(input);
  return label;
}

function 明細欄を作る(field) {
  const box = document.createElement("div");
  box.className = "lines";
  box.dataset.lines = field.name;

  const title = document.createElement("h4");
  title.textContent = field.label;
  box.appendChild(title);

  const rows = document.createElement("div");
  box.appendChild(rows);

  const 行追加 = () => {
    const row = document.createElement("div");
    row.className = "line-row";
    for (const child of field.children) row.appendChild(入力欄を作る(child));
    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "ghost";
    remove.textContent = "削除";
    remove.onclick = () => row.remove();
    row.appendChild(remove);
    rows.appendChild(row);
  };

  const add = document.createElement("button");
  add.type = "button";
  add.className = "ghost";
  add.textContent = "行を追加";
  add.onclick = 行追加;
  box.appendChild(add);

  行追加();
  return box;
}

function 操作入力を作る() {
  const op = 状態.操作定義.find((o) => o.name === $("操作選択").value);
  const box = $("操作入力");
  box.innerHTML = "";
  if (!op) return;

  $("操作説明").textContent = `区分：${op.area} ／ 内部名：${op.name}`;

  for (const field of op.fields) {
    box.appendChild(field.kind === "明細" ? 明細欄を作る(field) : 入力欄を作る(field));
  }
}

function 値を変換(input) {
  const value = input.value;
  const kind = input.dataset.kind;
  if (value === "" || value === null) return undefined;
  if (kind === "整数") return parseInt(value, 10);
  if (kind === "数値") return Number(value);
  if (kind === "真偽") return value === "true";
  if (kind === "文字列リスト") return value.split(",").map((s) => s.trim()).filter(Boolean);
  return value;
}

function 操作内容を集める() {
  const op = 状態.操作定義.find((o) => o.name === $("操作選択").value);
  const box = $("操作入力");
  const body = { 操作: op.name };

  for (const child of box.children) {
    if (child.dataset && child.dataset.lines) {
      const lines = [];
      for (const row of child.querySelectorAll(".line-row")) {
        const line = {};
        let hasValue = false;
        for (const input of row.querySelectorAll("input, select")) {
          const value = 値を変換(input);
          if (value !== undefined) { line[input.name] = value; hasValue = true; }
        }
        if (hasValue) lines.push(line);
      }
      body[child.dataset.lines] = lines;
    } else {
      for (const input of child.querySelectorAll("input, select")) {
        const value = 値を変換(input);
        if (value !== undefined) body[input.name] = value;
      }
    }
  }

  return body;
}

function 操作本文() {
  const 日時 = $("操作日時").value;
  return {
    内容: 操作内容を集める(),
    実行者: $("実行者").value || "admin",
    日時: 日時 ? new Date(日時).toISOString() : null,
    備考: $("操作備考").value || null,
  };
}

async function 操作を送る(event) {
  event.preventDefault();
  try {
    const result = await 取得("/api/操作?" + クエリ(), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(操作本文()),
    });
    知らせる(`登録しました（通し番号 ${result.通し番号}／${result.操作}）`);
    結果を表示("登録結果", result);
  } catch (error) {
    知らせる(error.message, false);
    結果を表示("エラー", { エラー: error.message });
  }
}

async function 試算する() {
  try {
    const result = await 取得("/api/試算?" + クエリ(), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ 操作一覧: [操作本文()] }),
    });
    知らせる("試算しました。履歴には残っていません。");
    結果を表示("試算結果", result);
  } catch (error) {
    知らせる(error.message, false);
    結果を表示("エラー", { エラー: error.message });
  }
}

function 結果を表示(title, data) {
  $("操作結果").innerHTML =
    `<div class="result"><strong>${title}</strong><pre>${JSON.stringify(data, null, 2)}</pre></div>`;
}

// ---------- 履歴 ----------

async function 履歴を読む(続き = false) {
  if (!続き) { 状態.履歴位置 = 0; $("履歴本体").innerHTML = ""; }
  const records = await 取得(`/api/履歴?開始=${状態.履歴位置}&件数=100`);
  const body = $("履歴本体");

  for (const record of records) {
    const tr = document.createElement("tr");
    const 内容 = { ...record.内容 };
    delete 内容.操作;
    for (const [value, className] of [
      [record.通し番号, "num"], [record.日時.replace("T", " ").slice(0, 19), ""],
      [record.実行者, ""], [record.操作, ""], [JSON.stringify(内容), ""],
    ]) {
      const td = document.createElement("td");
      td.className = className;
      td.textContent = String(value);
      tr.appendChild(td);
    }
    body.appendChild(tr);
    状態.履歴位置 = record.通し番号;
  }

  $("履歴もっと").hidden = records.length < 100;
}

// ---------- 画面の配線 ----------

$("点検ボタン").onclick = async () => {
  try {
    const result = await 取得("/api/点検");
    知らせる(
      `${result.説明}（記録 ${result.記録件数} 件／版 ${result.版}）`,
      result.一致);
  } catch (error) {
    知らせる(error.message, false);
  }
};

$("操作タブ").onclick = () => 画面切替("操作");
$("履歴タブ").onclick = () => { 画面切替("履歴"); 履歴を読む(); };
$("履歴もっと").onclick = () => 履歴を読む(true);
$("操作フォーム").onsubmit = 操作を送る;
$("試算ボタン").onclick = 試算する;
$("前ページ").onclick = () => { if (状態.ページ > 1) { 状態.ページ--; 表を読み込む(); } };
$("次ページ").onclick = () => { 状態.ページ++; 表を読み込む(); };
$("件数").onchange = () => { 状態.ページ = 1; 表を読み込む(); };
$("検索").oninput = () => { 状態.ページ = 1; 表を読み込む(); };
$("役割").onchange = 表定義を読む;
$("利用者").onchange = () => { $("実行者").value = $("利用者").value; 表定義を読む(); };

$("csvボタン").onclick = () => {
  if (!状態.現在の表) return;
  const params = クエリ(絞り込み値());
  window.location.href = `/api/表/${encodeURIComponent(状態.現在の表.名前)}/csv?${params}`;
};

起動().catch((error) => 知らせる(error.message, false));
