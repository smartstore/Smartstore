#nullable enable

using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Smartstore.Core.AI.Metadata;
using Smartstore.Json;

namespace Smartstore.Core.AI;

/// <summary>
/// Represents an AI conversation consisting of a sequence of messages.
/// </summary>
[JsonConverter(typeof(AIChatJsonConverter))]
public class AIChat(AIChatTopic topic)
{
    private IDictionary<string, object?>? _metadata;
    private readonly List<AIChatMessage> _messages = [];

    public AIChatTopic Topic { get; } = topic;

    /// <summary>
    /// Gets or sets the sum of reported usage across requests, including automatic continuations.
    /// Unreported or interrupted requests may be absent; null means no usage has been reported.
    /// </summary>
    public AITokenUsage? Usage { get; set; }

    /// <summary>
    /// The name of the AI model.
    /// <c>null</c> to use the default model.
    /// </summary>
    /// <example>gpt-4o</example>
    public string? ModelName { get; set; }

    /// <summary>
    /// The selected reasoning effort level (low, medium, high).
    /// <c>null</c> or <c>"auto"</c> to let the provider/model decide.
    /// </summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>
    /// Tools available for AI response generation, allowing for a combination of multiple tools.
    /// </summary>
    public AIResponseTool Tools { get; set; }

    public IReadOnlyList<AIChatMessage> Messages
        => _messages;

    /// <summary>
    /// Gets the initial user message.
    /// </summary>
    /// <example>Create a title for a blog post on the topic '{0}'</example>
    public AIChatMessage? InitialUserMessage { get; internal set; }

    /// <summary>
    /// Accumulates the usage reported for a completed provider request.
    /// A missing report preserves the current snapshot.
    /// </summary>
    public void AddUsage(AITokenUsage? usage)
    {
        if (usage == null)
        {
            return;
        }

        Usage = Usage?.Add(usage) ?? usage;
    }

    public bool HasMessages()
        => _messages.Count > 0;

    /// <summary>
    /// Adds messages. Empty messages are not added.
    /// </summary>
    /// <param name="messages">The messages to add.</param>
    public AIChat AddMessages(params AIChatMessage[] messages)
    {
        if (messages != null)
        {
            _messages.AddRange(messages.Where(x => x.Content.HasValue()));
        }

        return this;
    }

    /// <summary>
    /// Inserts messages at a given index. Empty messages are not inserted.
    /// </summary>
    /// <param name="messages">The messages to insert.</param>
    public AIChat InsertMessages(int index, params AIChatMessage[] messages)
    {
        if (messages != null)
        {
            _messages.InsertRange(index, messages.Where(x => x.Content.HasValue()));
        }

        return this;
    }

    /// <summary>
    /// Adds metadata using the expression of the caller.
    /// </summary>
    /// <typeparam name="T">The type of the metadata value.</typeparam>
    /// <param name="value">The metadata value.</param>
    /// <param name="expression">The expression of the caller.</param>
    /// <returns>The AIChat instance.</returns>
    public AIChat SetMetaData<T>(T value, [CallerArgumentExpression(nameof(value))] string? expression = null)
    {
        if (expression == null)
        {
            return this;
        }

        var propertyName = expression.Split('.').Last();
        Metadata[propertyName] = value;

        return this;
    }

    /// <summary>
    /// Adds metadata using the specified key and value.
    /// </summary>
    /// <param name="key">The key of the metadata.</param>
    /// <param name="value">The value of the metadata.</param>
    /// <returns>The AIChat instance.</returns>
    public AIChat SetMetaData(string key, object value)
    {
        if (string.IsNullOrEmpty(key) || value == null)
        {
            return this;
        }

        Metadata[key] = value;

        return this;
    }

    /// <summary>
    /// Gets or sets the metadata associated with the AIChat.
    /// </summary>
    [Polymorphic(WrapArrays = true)]
    public IDictionary<string, object?> Metadata
    {
        get => _metadata ??= new Dictionary<string, object?>();
        set => _metadata = value;
    }

    public override string ToString()
        => string.Join(" ", _messages.Select(x => x.ToString()));

    public string ToString(Func<AIChatMessage, bool> predicate)
        => string.Join(" ", _messages.Where(predicate).Select(x => x.ToString()));

    /// <summary>
    /// Formats all messages including the role.
    /// </summary>
    public string ToFullString()
        => string.Join(Environment.NewLine, _messages.Select(x => $"{x.Role,-10}: {x.Content}"));
}