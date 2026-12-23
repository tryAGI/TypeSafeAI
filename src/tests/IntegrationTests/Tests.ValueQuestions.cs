using System.Net;
using System.Text.Json;

namespace TypeSafeAI.IntegrationTests;

public partial class Tests
{
    private const string LiquidAnswers = """
        {"model":"d1.3-ultra","answers":{
          "payee":{"type":"text","text":"ACME SA","span":[0,7],"found":0.986},
          "total":{"type":"number","number":10.88,"unit":"USD","text":"10.88","span":null,"found":1,"confidence":0.999},
          "vat":{"type":"number","number":null,"unit":null,"text":null,"span":null,"found":0},
          "people":{"type":"number","number":26,"interval":[23,30],"unit":null},
          "due":{"type":"date","date":"2026-04-03","text":"03/04/2026","span":[60,70],"found":1},
          "pii":{"type":"spans","spans":[{"text":"Rachel Kim","span":[8,18],"found":0.997}],"count":1,"at_least":false,"presence":[0.997,0.1]},
          "glasses":{"type":"box","box":{"top":0.378,"bottom":0.522,"left":0.212,"right":0.296},"found":0.939,"confidence":0.8},
          "hat":{"type":"box","box":null,"found":0.02,"confidence":0.1},
          "faces":{"type":"boxes","boxes":[{"box":{"top":0.1,"bottom":0.2,"left":0.3,"right":0.4},"found":1,"confidence":0.5}],"count":1,"at_least":true,"presence":[1]},
          "topics":{"type":"choice","choices":["billing","delivery"],"probabilities":{"billing":0.9,"delivery":0.8,"other":0.1}},
          "plan":{"type":"choice","choice":"team","probabilities":{"free":0.1,"team":0.9},"confidence":0.8,"order":["team","free"]},
          "first":{"type":"time","start":3.32,"end":4.8,"found":0.997},
          "never":{"type":"time","start":null,"end":null,"found":0.01},
          "refunds":{"type":"times","times":[{"start":3.32,"end":4.8,"found":0.997}],"count":1,"at_least":false,"presence":[0.997]}
        },"usage":{"input_tokens":90,"output_tokens":0}}
        """;

    [TestMethod]
    public async Task LiquidValueQuestionsAndMediaRoundTrip()
    {
        using var http = new HttpClient(new StubHandler(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var root = json.RootElement;
            root.GetProperty("state").ValueKind.Should().Be(JsonValueKind.Null);
            root.GetProperty("images")[0].GetString().Should().Be("data:image/webp;base64,AQ==");
            root.GetProperty("audio")[0].GetString().Should().Be("data:audio/wav;base64,Ag==");
            var asked = root.GetProperty("questions");
            asked.GetProperty("total").GetRawText().Should().Be("""{"type":"number","instructions":"Total?","unit":"USD","parts":true}""");
            asked.GetProperty("people").GetRawText().Should().Be("""{"type":"number","instructions":"How many?","range":[0,100],"step":1}""");
            asked.GetProperty("topics").GetProperty("multiple").GetBoolean().Should().BeTrue();
            asked.GetProperty("plan").GetProperty("order").GetBoolean().Should().BeTrue();
            asked.GetProperty("plan").GetProperty("top").GetInt32().Should().Be(2);
            asked.GetProperty("refunds").GetProperty("max").GetInt32().Should().Be(8);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(LiquidAnswers) };
        }));
        using var client = CustomProviders.Liquid("fixture", http);
        var questions = new QuestionSet();
        var payee = questions.AddValue("payee", new TextQuestion("Who issued it?"));
        var total = questions.AddValue("total", new NumberQuestion("Total?") { Unit = "USD", FromMedia = true });
        var vat = questions.AddValue("vat", new NumberQuestion("VAT?"));
        var people = questions.AddValue("people", new NumberQuestion("How many?") { Range = (0, 100), Step = 1 });
        var due = questions.AddValue("due", new DateQuestion("Due?"));
        var pii = questions.AddValue("pii", new SpansQuestion("Personal data."));
        var glasses = questions.AddBox("glasses", new BoxQuestion("Glasses."));
        questions.AddBox("hat", new BoxQuestion("Hat."));
        var faces = questions.AddValue("faces", new BoxesQuestion("Faces."));
        var topics = questions.AddValue("topics", new MultipleChoiceQuestion(new Dictionary<string, JsonContent?>
            { ["billing"] = null, ["delivery"] = null, ["other"] = null }, "Topics?"));
        var plan = questions.AddChoice("plan", new ChoiceQuestion(new Dictionary<string, JsonContent?> { ["free"] = null, ["team"] = null }) { RankTop = 2 });
        var first = questions.AddValue("first", new TimeQuestion("First refund request."));
        var never = questions.AddValue("never", new TimeQuestion("A song."));
        var refunds = questions.AddValue("refunds", new TimesQuestion("Refund requests.") { Max = 8 });
        var options = new RequestOptions();
        options.Images.Add("receipt", ImageAsset.FromBytes([1], "webp"));
        options.Audio.Add(AudioAsset.FromBytes([2], "wav"));

        var result = await client.SystemOneAsync(JsonContent.Null, questions, requestOptions: options);

        result.Get(payee).Should().BeEquivalentTo(new { Text = "ACME SA", Span = new { Start = 0, End = 7 } });
        result.Get(total).Number.Should().Be(10.88);
        result.Get(total).Span.Should().BeNull();
        result.Get(vat).Number.Should().BeNull();
        result.Get(people).Interval.Should().Be((23d, 30d));
        result.Get(due).Date.Should().Be(new DateOnly(2026, 4, 3));
        result.Get(pii).Spans.Should().ContainSingle().Which.Text.Should().Be("Rachel Kim");
        result.Get(glasses).Found.Should().Be(0.939);
        result.Response.Get<BoxNotFoundAnswer>("hat").Found.Should().Be(0.02);
        result.Get(faces).AtLeast.Should().BeTrue();
        result.Get(faces).Items[0].Box.Left.Should().Be(0.3);
        result.Get(topics).Choices.Should().Equal("billing", "delivery");
        result.Get(plan).Order.Should().Equal("team", "free");
        result.Get(first).Moment!.Start.Should().Be(TimeSpan.FromSeconds(3.32));
        result.Get(never).Moment.Should().BeNull();
        result.Get(refunds).Moments.Should().ContainSingle();
        result.Get(refunds).RawJson.GetProperty("count").GetInt32().Should().Be(1);
    }

    [TestMethod]
    public async Task ExtractAndLocateReturnExactSpans()
    {
        using var mercuryHttp = new HttpClient(new StubHandler(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            json.RootElement.GetProperty("questions").GetProperty("customer").GetRawText().Should()
                .Be("""{"type":"extract","criteria":{"name":"Name","email":"Email"},"source":"body","threshold":0.5,"snap_to_words":false}""");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                {"model":"mercury-decide","answers":{"customer":{"type":"extract","spans":{"name":[{"text":"Maria","start":0,"end":5,"confidence":0.9}],"email":[]},"not_stated":{"name":0.01,"email":0.99}}},"usage":{"input_tokens":9,"output_tokens":0}}
                """) };
        }));
        using var mercury = CustomProviders.Inception("fixture", mercuryHttp);
        var questions = new QuestionSet();
        var customer = questions.AddValue("customer", new ExtractQuestion(new Dictionary<string, string> { ["name"] = "Name", ["email"] = "Email" })
            { Source = "body", Threshold = 0.5, SnapToWords = false });
        var extracted = (await mercury.SystemOneAsync(JsonContent.Parse("""{"body":"Maria here"}"""), questions)).Get(customer);
        extracted.Text("name").Should().Be("Maria");
        extracted.Text("email").Should().BeNull();
        extracted.NotStated["email"].Should().Be(0.99);

        using var perplexityHttp = new HttpClient(new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
            {"model":"pplx-decider-v1.3","answers":{"email":{"type":"locate","spans":[{"start":3,"end":8,"text":"a@b.c","score":0.99}]}},"usage":{"input_tokens":9,"output_tokens":0}}
            """) })));
        using var perplexity = CustomProviders.Perplexity("fixture", perplexityHttp);
        var located = new QuestionSet();
        var email = located.AddValue("email", new LocateQuestion("email address"));
        (await perplexity.SystemOneAsync("me a@b.c", located)).Get(email).Spans[0].Should().Be(new TextSpan("a@b.c", 3, 8, 0.99));
    }

    [TestMethod]
    public async Task ClefOmniSendsEveryModalityAndUnwrapsTheWorkersAiEnvelope()
    {
        using var http = new HttpClient(new StubHandler(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            json.RootElement.GetProperty("images")[0].GetString().Should().StartWith("data:image/jpeg;base64,");
            json.RootElement.GetProperty("audio")[0].GetString().Should().StartWith("data:audio/mpeg;base64,");
            json.RootElement.GetProperty("videos")[0].GetString().Should().StartWith("data:video/mp4;base64,");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent("{\"result\":" + CelerisResponse + ",\"success\":true,\"errors\":[]}"),
            };
        }));
        using var client = CustomProviders.Cloudflare("fixture", "account", http);
        var options = new RequestOptions();
        options.Images.Add("frame", ImageAsset.FromBytes([1], "jpg"));
        options.Audio.Add(AudioAsset.FromBytes([2], "mp3"));
        options.Videos.Add(VideoAsset.FromBytes([3], "mp4"));
        var response = await client.SystemOneAsync("fixture", CelerisQuestions(), requestOptions: options);
        response.Get<ChoiceAnswer>("team").Choice.Should().Be("billing");

        Func<Task> call = async () => await client.SystemOneAsync("fixture", CelerisQuestions(), model: "clef-flash", requestOptions: options);
        await call.Should().ThrowAsync<NotSupportedException>();
        call = async () => await client.SystemOneAsync("fixture", CelerisQuestions(), model: "../clef");
        await call.Should().ThrowAsync<ArgumentException>();
    }

    [TestMethod]
    [DataRow(SystemOneProvider.Nace)]
    [DataRow(SystemOneProvider.Baseten)]
    [DataRow(SystemOneProvider.MicrosoftDecision)]
    public async Task NewImageProfilesUseTheirDocumentedShapes(SystemOneProvider provider)
    {
        using var http = new HttpClient(new StubHandler(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var root = json.RootElement;
            const string url = "data:image/png;base64,iVBORw==";
            if (provider == SystemOneProvider.Nace) root.GetProperty("images")[0].GetString().Should().Be(url);
            else if (provider == SystemOneProvider.MicrosoftDecision)
                root.GetProperty("assets").GetProperty("receipt").GetRawText().Should().Be("""{"type":"image","format":"png","data_base64":"iVBORw=="}""");
            else
            {
                var content = root.GetProperty("state").GetProperty("messages")[0].GetProperty("content");
                content[0].GetProperty("text").GetString().Should().Be("See image:receipt");
                content[2].GetProperty("image_url").GetProperty("url").GetString().Should().Be(url);
            }
            return CelerisOk();
        }));
        using var client = HostedClient(provider, http);
        var options = new RequestOptions();
        options.Images.Add("receipt", ImageAsset.FromBytes([137, 80, 78, 71], "png"));
        (await client.SystemOneAsync("See image:receipt", CelerisQuestions(), requestOptions: options)).Get<NoulAnswer>("matches").Noul.Should().Be(0.95);
    }

    [TestMethod]
    public async Task UnsupportedMediaAndValueQuestionsFailBeforeHttp()
    {
        using var http = new HttpClient(new StubHandler((_, _) => throw new AssertFailedException("Invalid request reached HTTP.")));
        using var typeSafe = new TypeSafeClient("fixture", http);
        using var celeris = CustomProviders.Celeris("fixture", http);
        using var liquid = CustomProviders.Liquid("fixture", http);
        using var inception = CustomProviders.Inception("fixture", http);
        using var perplexity = CustomProviders.Perplexity("fixture", http);
        var audio = new RequestOptions();
        audio.Audio.Add(AudioAsset.FromBytes([1], "wav"));
        var webp = new RequestOptions();
        webp.Images.Add("photo", ImageAsset.FromBytes([1], "webp"));
        foreach (var client in new[] { typeSafe, celeris, inception })
        {
            Func<Task> send = async () => await client.SystemOneAsync("fixture", CelerisQuestions(), requestOptions: audio);
            await send.Should().ThrowAsync<NotSupportedException>();
            send = async () => await client.SystemOneAsync("photo", CelerisQuestions(), requestOptions: webp);
            await send.Should().ThrowAsync<NotSupportedException>();
        }
        static Dictionary<string, Question> One(Question question) => new() { ["q"] = question };
        Func<Task> call = async () => await liquid.SystemOneAsync("fixture", One(new TimesQuestion("Refunds.")));
        await call.Should().ThrowAsync<ArgumentException>();
        call = async () => await liquid.SystemOneAsync("fixture", One(new BoxesQuestion("Faces.")));
        await call.Should().ThrowAsync<ArgumentException>();
        call = async () => await liquid.SystemOneAsync("fixture", One(new ExtractQuestion("Name.")));
        await call.Should().ThrowAsync<NotSupportedException>();
        call = async () => await inception.SystemOneAsync(JsonContent.Parse("""{"body":"text"}"""), One(new ExtractQuestion("Name.")));
        await call.Should().ThrowAsync<ArgumentException>();
        call = async () => await perplexity.SystemOneAsync(JsonContent.Parse("""{"body":"text"}"""), One(new LocateQuestion("Name.")));
        await call.Should().ThrowAsync<NotSupportedException>();
        call = async () => await perplexity.SystemOneAsync("fixture", One(ChoiceQuestion.FromValues(["a", "b"]) with { RankTop = 1 }));
        await call.Should().ThrowAsync<NotSupportedException>();
        ((Action)(() => _ = new SpansQuestion("All.") { Max = 65 })).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => AudioAsset.FromBytes([1], "aiff"))).Should().Throw<ArgumentException>();
    }

    [TestMethod]
    public void RecordedMercuryExtractResponseIsTyped()
    {
        // Recorded from the live API on 2026-12-23.
        var response = TypeSafeClient.FromHttpResponse("""
            {"model":"mercury-decide","answers":{"customer":{"type":"extract","spans":{"name":[{"text":"Maria Lopez","start":12,"end":23,"confidence":0.9998}],"email":[]},"not_stated":{"name":0.0002,"email":1.0}}},"usage":{"input_tokens":123,"output_tokens":0,"cost":0.0},"elapsedMs":130.9}
            """);
        var customer = response.Get<ExtractAnswer>("customer");
        customer.Text("name").Should().Be("Maria Lopez");
        customer.Text("email").Should().BeNull();
        customer.NotStated["email"].Should().Be(1);
    }

    [TestMethod]
    public void UnknownShapeOfAKnownValueTypeStaysRaw()
    {
        var response = TypeSafeClient.FromHttpResponse("""{"model":"other","answers":{"q":{"type":"spans","regions":[1]}},"usage":{"input_tokens":1,"output_tokens":0}}""");
        response.Get<RawAnswer>("q").Value.GetProperty("regions").GetArrayLength().Should().Be(1);
    }
}
