using System;
using System.Net;
using System.Net.Http;
using System.Text;
using VisualLogic.Companion;
using VisualLogicCompanion;
using Xunit;

public class WebTests : IDisposable
{
    const string Token = "0123456789abcdef0123456789abcdef0123456789abcdef";
    readonly FakeMod mod = new FakeMod();
    readonly Link link;
    readonly WebHost web;
    readonly HttpClient http = new HttpClient();

    public WebTests()
    {
        mod.WriteDiscovery();
        mod.WriteHello(Link.SystemClock());
        mod.WriteState(FakeMod.SampleState());
        link = new Link(mod.Root);
        link.Tick();
        web = new WebHost(link, Token, 0);
        web.Start();
    }

    public void Dispose() { web.Dispose(); http.Dispose(); mod.Dispose(); }

    string Url(string path) { return "http://127.0.0.1:" + web.Port + path; }

    HttpRequestMessage Req(HttpMethod m, string path, string token = Token)
    {
        var r = new HttpRequestMessage(m, Url(path));
        if (token != null) r.Headers.Add("Authorization", "Bearer " + token);
        return r;
    }

    [Fact]
    public void The_page_needs_no_token_but_the_api_does()
    {
        var page = http.GetAsync(Url("/")).Result;
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Visual Logic Companion", page.Content.ReadAsStringAsync().Result);
        Assert.Equal(HttpStatusCode.Unauthorized, http.SendAsync(Req(HttpMethod.Get, "/api/status", null)).Result.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, http.SendAsync(Req(HttpMethod.Get, "/api/status", Token.Replace('0', '1'))).Result.StatusCode);
    }

    [Fact]
    public void Status_and_state_come_back()
    {
        string error;
        var status = MiniJson.ParseObject(http.SendAsync(Req(HttpMethod.Get, "/api/status")).Result.Content.ReadAsStringAsync().Result, out error);
        Assert.Equal("connected", status.Str("link"));
        Assert.Equal("1.0", status.Obj("app").Str("protocol"));
        var state = MiniJson.ParseObject(http.SendAsync(Req(HttpMethod.Get, "/api/state")).Result.Content.ReadAsStringAsync().Result, out error);
        Assert.Single(state.List("buttons"));
    }

    [Fact]
    public void Another_host_name_or_origin_is_refused()
    {
        var r = Req(HttpMethod.Get, "/api/status");
        r.Headers.Host = "evil.example:" + web.Port;
        Assert.Equal((HttpStatusCode)421, http.SendAsync(r).Result.StatusCode);
        r = Req(HttpMethod.Get, "/api/status");
        r.Headers.Add("Origin", "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, http.SendAsync(r).Result.StatusCode);
        r = Req(HttpMethod.Get, "/api/status");
        r.Headers.Add("Origin", "http://localhost:" + web.Port);
        Assert.Equal(HttpStatusCode.OK, http.SendAsync(r).Result.StatusCode);
    }

    [Fact]
    public void A_command_waits_for_visual_logics_answer()
    {
        var r = Req(HttpMethod.Post, "/api/commands");
        r.Content = new StringContent("{\"name\":\"dashboard.press\",\"args\":{\"id\":\"1/Main/3/0\"}}", Encoding.UTF8, "application/json");
        var send = http.SendAsync(r);
        // play the game: the link writes the command, the mod answers, the link reads the answer
        for (int i = 0; i < 40 && !send.IsCompleted; i++)
        {
            link.Tick();
            mod.HandleCommands(Link.SystemClock());
            System.Threading.Thread.Sleep(25);
        }
        string error;
        var answer = MiniJson.ParseObject(send.Result.Content.ReadAsStringAsync().Result, out error);
        Assert.True(answer.Bool("ok"), answer.Str("message"));
        Assert.True(answer.Bool("final"));
    }
}
