# Audio, video, and value answers

Some decision providers do more than classify text. This guide covers what the
SDK exposes beyond Noul, choice, score, and images.

| Need | Question | Provider |
|---|---|---|
| Judge tone, pacing, or content of a recording | Any, with `RequestOptions.Audio` | `Liquid`, `Cloudflare` (Clef-Omni) |
| Judge a short video with its sound | Any, with `RequestOptions.Videos` | `Cloudflare` (Clef-Omni) |
| Find moments in a call | `TimeQuestion`, `TimesQuestion` | `Liquid` d1.3 |
| Copy exact fields, and know what is missing | `ExtractQuestion` | `Inception` |
| Find a passage in text or web results | `LocateQuestion` | `Perplexity` v1.3 |
| Find all personal data | `SpansQuestion` | `Liquid` |
| Read a value from text | `TextQuestion`, `NumberQuestion`, `DateQuestion` | `Liquid` |
| Read a total from a photo or recording | `NumberQuestion` or `DateQuestion` with `FromMedia = true` | `Liquid` d1.3 |
| Estimate a quantity with an interval | `NumberQuestion` with `Range` | `Liquid` |
| Locate one or all objects | `BoxQuestion`, `BoxesQuestion` | `Liquid`; `BoxQuestion` also on Jev |
| Pick every option that applies | `MultipleChoiceQuestion` | `Liquid` |
| Rank options | `ChoiceQuestion` with `RankTop` | `Liquid` d1.3 |

## Audio

```csharp
using var client = CustomProviders.Liquid("LIQUID_API_KEY");
var questions = new QuestionSet();
var upset = questions.AddNoul("upset", new NoulQuestion("Does the caller sound upset?"));
var refunds = questions.AddValue("refunds", new TimesQuestion("Every time the caller asks for a refund."));
var options = new RequestOptions();
options.Audio.Add(await AudioAsset.FromFileAsync("call.wav"));

var result = await client.SystemOneAsync(JsonContent.Null, questions, requestOptions: options);
Console.WriteLine(result.Get(upset).Noul);
foreach (var moment in result.Get(refunds).Moments)
    Console.WriteLine($"{moment.Start} to {moment.End}");
```

Liquid accepts up to 8 WAV, MP3, FLAC, or OGG clips, 300 seconds in total, and
allows a null state when the questions are about media alone. Its whole request
body is limited to 4.5 MB. Clef-Omni accepts up to 4 WAV or MP3 clips and 2 MP4 or
WebM videos of up to 60 seconds.

## Extraction

```csharp
using var client = CustomProviders.Inception("INCEPTION_API_KEY");
var questions = new QuestionSet();
var customer = questions.AddValue("customer", new ExtractQuestion(new Dictionary<string, string>
{
    ["name"] = "The customer's name",
    ["email"] = "The customer's email",
}));
var answer = (await client.SystemOneAsync("This is Maria Lopez, order A-1042.", questions)).Get(customer);
Console.WriteLine(answer.Text("name"));
Console.WriteLine(answer.NotStated["email"]);
```

Spans are copied, not generated. `NotStated` separates "the text does not say"
from "the model is unsure".

## Reading the answers

- Value answers are read with `Get`. They cannot be used in custom projections.
- A missing Liquid box is a `BoxNotFoundAnswer`, so check
  `response.Answers["name"] is BoxAnswer` when the target may be absent.
- A provider shape that the SDK does not model stays a `RawAnswer`.
- Media type, count, size, and question support are checked before HTTP. Duration,
  resolution, and token limits are checked by the server.
- Perplexity web grounding is available through `ExtraBody["mode"]` with the value
  `web_grounding`; its sources are in `response.RawJson`.

The offline tests use synthetic responses based on the providers' published
contracts. On 2026-12-23, one live request each confirmed the response shapes of
Liquid `d1.3-ultra` (audio, `time`, `number`, and `date`), Clef-Omni (audio), and
Mercury `extract`. Mercury answered on the third attempt; the first two timed out.
None of this establishes model quality; check audio timestamps on your own recordings.

The live checks have the test category `Live`. Each sends one small paid request and
is skipped without its key: `LIQUID_API_KEY`, `INCEPTION_API_KEY`, or
`CLOUDFLARE_API_TOKEN` with `CLOUDFLARE_ACCOUNT_ID`.
