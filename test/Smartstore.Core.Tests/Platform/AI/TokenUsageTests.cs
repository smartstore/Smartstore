using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using Smartstore.Core.AI;
using Smartstore.Core.AI.Metadata;

namespace Smartstore.Core.Tests.Platform.AI;

[TestFixture]
public class TokenUsageTests
{
    [Test]
    public async Task Streaming_keeps_latest_snapshot_at_length_finish()
    {
        using var provider = new TestProvider();
        var chat = new AIChat(AIChatTopic.Text) { Usage = new(100, 20, 120) };
        var requests = new Queue<AIChatCompletionResponse[]>([
            [new("First") { Usage = new(10, 1, 11) }, new(null, FinishReason: "length") { Usage = new(10, 5, 15) }],
            [new("Second", FinishReason: "stop"), new(null) { Usage = new(20, 8, 28) }]
        ]);

        var chunks = new List<AIChatCompletionResponse>();
        await foreach (var chunk in provider.StreamAsync(chat, requests))
        {
            chunks.Add(chunk);
        }

        Assert.That(chat.Usage, Is.EqualTo(new AITokenUsage(130, 33, 163)));
        Assert.That(string.Concat(chunks.Select(x => x.Content)), Is.EqualTo("FirstSecond"));
        Assert.That(requests, Is.Empty);
        Assert.That(chunks.Where(x => x.Usage != null).Select(x => x.Usage),
            Is.EqualTo(new[] { new AITokenUsage(10, 1, 11) }));
        Assert.That(chat.Messages.Single().Content, Is.EqualTo("FirstSecond"));
    }

    [Test]
    public async Task Suggestion_stream_discards_excess_answers_but_keeps_final_usage()
    {
        using var provider = new TestProvider();
        var chat = new AIChat(AIChatTopic.Suggestion);
        var requests = new Queue<AIChatCompletionResponse[]>([
            [new("One¶Two¶Excess"), new("More excess"), new(null, FinishReason: "stop") { Usage = new(10, 5, 15) }]
        ]);
        var chunks = new List<AIChatCompletionResponse>();
        await foreach (var chunk in provider.StreamAsync(chat, requests, 2))
        {
            chunks.Add(chunk);
        }

        Assert.That(string.Concat(chunks.Select(x => x.Content)), Is.EqualTo("OneTwo"));
        Assert.That(chat.Messages.Select(x => x.Content), Is.EqualTo(new[] { "One", "Two" }));
        Assert.That(chat.Usage, Is.EqualTo(new AITokenUsage(10, 5, 15)));
    }

    [Test]
    public async Task Non_streaming_counts_each_continuation_once()
    {
        using var provider = new TestProvider();
        var chat = new AIChat(AIChatTopic.Text);
        var requests = new Queue<AIChatCompletionResponse>([
            new("First", FinishReason: "length") { Usage = new(10, 5, 15) },
            new("Second", FinishReason: "stop") { Usage = new(20, 8, 31) }
        ]);

        Assert.That(await provider.CompleteAsync(chat, requests), Is.EqualTo("FirstSecond"));
        Assert.That(chat.Usage, Is.EqualTo(new AITokenUsage(30, 13, 46)));
    }

    [Test]
    public async Task Missing_usage_remains_unknown()
    {
        using var provider = new TestProvider();
        var chat = new AIChat(AIChatTopic.Text);
        await provider.CompleteAsync(chat, new([new("Answer", FinishReason: "stop")]));
        Assert.That(chat.Usage, Is.Null);
    }

    [Test]
    public void Missing_usage_preserves_snapshot_and_reported_zero_creates_a_new_one()
    {
        var chat = new AIChat(AIChatTopic.Text);
        var first = new AITokenUsage(10, 5, 18);
        chat.AddUsage(first);
        Assert.That(chat.Usage, Is.SameAs(first));

        chat.AddUsage(null);
        Assert.That(chat.Usage, Is.SameAs(first));

        chat.AddUsage(new(0, 0, 0));
        Assert.That(chat.Usage, Is.EqualTo(first));
        Assert.That(chat.Usage, Is.Not.SameAs(first));
    }

    [Test]
    public void Cache_serialization_preserves_usage_and_reads_legacy_chats()
    {
        var chat = new AIChat(AIChatTopic.Text) { Usage = new(30, 13, 43) };
        chat.UserTopic("Hello");
        var restored = JsonSerializer.Deserialize<AIChat>(JsonSerializer.Serialize(chat));
        Assert.That(restored.Usage, Is.EqualTo(chat.Usage));
        Assert.That(restored.Messages.Single().Content, Is.EqualTo("Hello"));

        var legacy = JsonSerializer.Deserialize<AIChat>("{\"Topic\":0,\"Messages\":[]}");
        Assert.That(legacy.Usage, Is.Null);
    }

    private class Settings : AIProviderSettingsBase
    {
    }

    private class TestProvider : AIProviderBase
    {
        public TestProvider() : base(Mock.Of<IAIMetadataLoader>(), "Test")
        {
        }

        public override bool IsActive() => true;

        public Task<string> CompleteAsync(AIChat chat, Queue<AIChatCompletionResponse> requests)
            => ProcessChatAsync(chat, new Settings(), () => Task.FromResult(requests.Dequeue()), _ => { });

        public IAsyncEnumerable<AIChatCompletionResponse> StreamAsync(AIChat chat, Queue<AIChatCompletionResponse[]> requests, int numAnswers = 1)
            => ProcessChatAsStreamAsync(chat, new Settings(), numAnswers, _ => EnumerateAsync(requests.Dequeue()), _ => { });

        private static async IAsyncEnumerable<AIChatCompletionResponse> EnumerateAsync(AIChatCompletionResponse[] responses)
        {
            await Task.Yield();
            foreach (var response in responses)
            {
                yield return response;
            }
        }
    }
}
