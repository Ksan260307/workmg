using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace WorkMg.Tests;

/// <summary>Web API と画面ファイルの動作確認。</summary>
public class ApiTests : IClassFixture<ApiTests.Host>
{
    private readonly Host _host;

    public ApiTests(Host host) => _host = host;

    /// <summary>ファイルを使わずメモリ上で動かす試験用の起動設定。</summary>
    public sealed class Host : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
            => builder.UseSetting("保存方式", "メモリ").UseSetting("初期データ", "あり");
    }

    private HttpClient Client => _host.CreateClient();

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task 画面が表示できる()
    {
        var response = await Client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("業務管理システム", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 画面が使う部品も配信される()
    {
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync("/app.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync("/style.css")).StatusCode);
    }

    [Fact]
    public async Task 操作の入力欄の説明を取得できる()
    {
        var json = await ReadJson(await Client.GetAsync("/api/操作定義"));

        Assert.True(json.GetArrayLength() >= 40);
        var 出勤 = json.EnumerateArray().Single(e => e.GetProperty("name").GetString() == "ClockIn");
        Assert.Equal("勤怠", 出勤.GetProperty("area").GetString());
        Assert.Contains(出勤.GetProperty("fields").EnumerateArray(),
            f => f.GetProperty("name").GetString() == "EmployeeId" && f.GetProperty("required").GetBoolean());
    }

    [Fact]
    public async Task 一覧を取得できる()
    {
        var json = await ReadJson(await Client.GetAsync("/api/表/在庫一覧?役割=管理者&件数=100"));

        Assert.Equal("倉庫", json.GetProperty("区分").GetString());
        Assert.True(json.GetProperty("総件数").GetInt32() > 0);
        Assert.Contains(json.GetProperty("列").EnumerateArray(), c => c.GetString() == "在庫数");
    }

    [Fact]
    public async Task 役割によって見える項目が変わる()
    {
        var 管理者 = await ReadJson(await Client.GetAsync("/api/表/在庫一覧?役割=管理者"));
        var 倉庫担当 = await ReadJson(await Client.GetAsync("/api/表/在庫一覧?役割=倉庫担当"));

        var 管理者の列 = 管理者.GetProperty("列").EnumerateArray().Select(c => c.GetString()).ToList();
        var 倉庫担当の列 = 倉庫担当.GetProperty("列").EnumerateArray().Select(c => c.GetString()).ToList();

        Assert.Contains("在庫金額", 管理者の列);
        Assert.DoesNotContain("在庫金額", 倉庫担当の列);
    }

    [Fact]
    public async Task 使える一覧が役割ごとに変わる()
    {
        var 経営 = await ReadJson(await Client.GetAsync("/api/表定義?役割=経営"));
        var 一般 = await ReadJson(await Client.GetAsync("/api/表定義?役割=一般"));

        Assert.True(経営.GetArrayLength() > 一般.GetArrayLength());
    }

    [Fact]
    public async Task CSVで書き出せる()
    {
        var response = await Client.GetAsync("/api/表/商品一覧/csv?役割=管理者");
        var bytes = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Contains("商品コード", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 操作を登録できる()
    {
        var response = await Client.PostAsJsonAsync("/api/操作", new
        {
            内容 = new { 操作 = "RegisterDepartment", Id = "D900", Name = "試験部門" },
            実行者 = "admin",
            日時 = "2026-05-01T09:00:00+09:00",
        });

        var json = await ReadJson(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("RegisterDepartment", json.GetProperty("操作").GetString());
        Assert.True(json.GetProperty("通し番号").GetInt64() > 0);

        var 部門 = await ReadJson(await Client.GetAsync("/api/表/部門一覧?役割=管理者&件数=1000"));
        Assert.Contains(部門.GetProperty("行").EnumerateArray(),
            r => r.GetProperty("部門コード").GetString() == "D900");
    }

    [Fact]
    public async Task 業務ルールに反する操作は理由つきで断られる()
    {
        var response = await Client.PostAsJsonAsync("/api/操作", new
        {
            内容 = new { 操作 = "RegisterEmployee", Id = "E900", Name = "所属なし", DepartmentId = "存在しない部門" },
            実行者 = "admin",
        });

        var json = await ReadJson(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("登録されていません", json.GetProperty("エラー").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 知らない操作は断られる()
    {
        var response = await Client.PostAsJsonAsync("/api/操作", new
        {
            内容 = new { 操作 = "そんな操作はない", Id = "X" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 履歴を読み出せる()
    {
        var json = await ReadJson(await Client.GetAsync("/api/履歴?開始=0&件数=5"));

        Assert.Equal(5, json.GetArrayLength());
        Assert.Equal(1, json[0].GetProperty("通し番号").GetInt64());
        Assert.False(string.IsNullOrWhiteSpace(json[0].GetProperty("操作").GetString()));
    }

    [Fact]
    public async Task 点検で履歴といまの状態が一致していることを確認できる()
    {
        var json = await ReadJson(await Client.GetAsync("/api/点検"));

        Assert.True(json.GetProperty("一致").GetBoolean());
        Assert.Equal(
            json.GetProperty("いまの状態の指紋").GetString(),
            json.GetProperty("組み立て直した指紋").GetString());
    }

    [Fact]
    public async Task 試算しても本番の状態は変わらない()
    {
        var before = await ReadJson(await Client.GetAsync("/api/点検"));

        var response = await Client.PostAsJsonAsync("/api/試算", new
        {
            操作一覧 = new[]
            {
                new { 内容 = new { 操作 = "RegisterProduct", Id = "P900", Name = "試算商品", SalesPrice = 100 } },
            },
        });

        var json = await ReadJson(response);
        var after = await ReadJson(await Client.GetAsync("/api/点検"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, json.GetProperty("試した件数").GetInt32());
        Assert.True(json.GetProperty("本番の状態は変わっていない").GetBoolean());
        Assert.Equal(
            before.GetProperty("いまの状態の指紋").GetString(),
            after.GetProperty("いまの状態の指紋").GetString());
    }

    [Fact]
    public async Task 役割の一覧を取得できる()
    {
        var json = await ReadJson(await Client.GetAsync("/api/役割"));
        var roles = json.EnumerateArray().Select(r => r.GetString()).ToList();

        Assert.Contains("管理者", roles);
        Assert.Contains("一般", roles);
    }

    [Fact]
    public async Task システム情報を取得できる()
    {
        var json = await ReadJson(await Client.GetAsync("/api/情報"));

        Assert.Contains("様式", json.GetProperty("版").GetString()!, StringComparison.Ordinal);
        Assert.True(json.GetProperty("操作の種類数").GetInt32() >= 40);
        Assert.True(json.GetProperty("一覧の種類数").GetInt32() >= 20);
    }

    [Fact]
    public async Task 一覧の並び替えとページ送りができる()
    {
        var 一件目 = await ReadJson(await Client.GetAsync("/api/表/商品一覧?役割=管理者&件数=1&ページ=1&並び=商品コード"));
        var 二件目 = await ReadJson(await Client.GetAsync("/api/表/商品一覧?役割=管理者&件数=1&ページ=2&並び=商品コード"));

        Assert.Equal(1, 一件目.GetProperty("行").GetArrayLength());
        Assert.NotEqual(
            一件目.GetProperty("行")[0].GetProperty("商品コード").GetString(),
            二件目.GetProperty("行")[0].GetProperty("商品コード").GetString());
    }

    [Fact]
    public async Task 一般社員は自分の分だけ見える()
    {
        var json = await ReadJson(await Client.GetAsync("/api/表/勤怠日次?利用者=E002&役割=一般&件数=1000"));

        Assert.All(json.GetProperty("行").EnumerateArray(),
            row => Assert.Equal("E002", row.GetProperty("社員コード").GetString()));
    }

    [Fact]
    public async Task 用意していない一覧を指定すると断られる()
    {
        var response = await Client.GetAsync("/api/表/そんな一覧はない");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
