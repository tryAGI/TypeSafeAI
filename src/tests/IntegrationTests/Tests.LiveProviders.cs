using System.Buffers.Binary;

namespace TypeSafeAI.IntegrationTests;

// One short paid request per provider. They check that real responses match the shapes the offline tests assume,
// not model quality, and are skipped without the provider's key.
public partial class Tests
{
    [TestMethod, TestCategory("Live")]
    public async Task Live_LiquidReadsTextAndAudio()
    {
        using var client = CustomProviders.Liquid(RequireVariable("LIQUID_API_KEY"));
        var questions = new QuestionSet();
        var speech = questions.AddNoul("speech", new NoulQuestion("Is a person speaking in the recording?"));
        var beep = questions.AddValue("beep", new TimeQuestion("The beep."));
        var total = questions.AddValue("total", new NumberQuestion("What is the invoice total?") { Unit = "USD" });
        var due = questions.AddValue("due", new DateQuestion("When is the invoice due?"));
        var options = new RequestOptions();
        options.Audio.Add(AudioAsset.FromBytes(BeepWav(), "wav"));

        var result = await client.SystemOneAsync("Invoice 17: total 42.50 USD, due 2026-04-03.", questions, requestOptions: options);

        Console.WriteLine(result.Response.RawJson);
        result.Get(speech).Noul.Should().BeInRange(0, 1);
        result.Get(beep).Found.Should().BeInRange(0, 1);
        result.Get(total).Number.Should().Be(42.5);
        result.Get(due).Date.Should().Be(new DateOnly(2026, 4, 3));
    }

    [TestMethod, TestCategory("Live")]
    public async Task Live_ClefOmniHearsAudio()
    {
        using var client = CustomProviders.Cloudflare(RequireVariable("CLOUDFLARE_API_TOKEN"), RequireVariable("CLOUDFLARE_ACCOUNT_ID"));
        var questions = new QuestionSet();
        var speech = questions.AddNoul("speech", new NoulQuestion("Is a person speaking in the recording?"));
        var options = new RequestOptions();
        options.Audio.Add(AudioAsset.FromBytes(BeepWav(), "wav"));

        var result = await client.SystemOneAsync("Judge the attached recording.", questions, requestOptions: options);

        Console.WriteLine(result.Response.RawJson);
        result.Get(speech).Noul.Should().BeInRange(0, 1);
    }

    [TestMethod, TestCategory("Live")]
    public async Task Live_MercuryExtractsExactSpans()
    {
        using var client = CustomProviders.Inception(RequireVariable("INCEPTION_API_KEY"));
        var questions = new QuestionSet();
        var customer = questions.AddValue("customer", new ExtractQuestion(new Dictionary<string, string>
        {
            ["name"] = "The customer's full name",
            ["email"] = "The customer's email address",
        }));

        var result = await client.SystemOneAsync("Hi, this is Maria Lopez. My order arrived broken.", questions);

        Console.WriteLine(result.Response.RawJson);
        result.Get(customer).Text("name").Should().Be("Maria Lopez");
        result.Get(customer).NotStated["email"].Should().BeGreaterThan(0.5);
    }

    private static string RequireVariable(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new AssertInconclusiveException($"{name} environment variable is not found.");

    /// <summary>Two seconds of 16 kHz mono PCM: silence with a 440 Hz beep between 1.0 and 1.5 seconds.</summary>
    private static byte[] BeepWav()
    {
        const int rate = 16_000;
        const int samples = 2 * rate;
        var wav = new byte[44 + samples * 2];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), samples * 2);
        for (var i = rate; i < rate * 3 / 2; i++)
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), (short)(12_000 * Math.Sin(2 * Math.PI * 440 * i / rate)));
        return wav;
    }
}
