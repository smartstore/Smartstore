using Smartstore.Core.AI.Metadata;
using Smartstore.Core.AI.Prompting;
using Smartstore.Core.Content.Media;
using Smartstore.Core.Localization;
using Smartstore.IO;
using Smartstore.Threading;
using Smartstore.Utilities;
using System.Text.Json;

namespace Smartstore.Core.AI;

/// <summary>
/// A base class to implement <see cref="IAIProvider"/>.
/// </summary>
public abstract class AIProviderBase : Disposable, IAIProvider
{
    /// <summary>
    /// The character used to split streamed AI responses.
    /// </summary>
    protected const char AnswerSeparator = '¶';

    /// <summary>
    /// The finish reason when the AI response has been fully transmitted.
    /// </summary>
    protected const string CompletedReason = "stop";

    /// <summary>
    /// The finish reason if the token limit is reached and the AI's response is incomplete (chunked).
    /// Further "go on" completion request(s) are needed.
    /// </summary>
    protected const string ContinueReason = "length";

    private readonly IAIMetadataLoader _metadataLoader;
    private readonly string _moduleSystemName;
    private AIMetadata _metadata;

    public AIProviderBase(IAIMetadataLoader metadataLoader, string moduleSystemName)
    {
        Guard.NotEmpty(moduleSystemName);
        
        _metadataLoader = Guard.NotNull(metadataLoader);
        _moduleSystemName = moduleSystemName;
    }

    public Localizer T { get; set; } = NullLocalizer.Instance;

    public abstract bool IsActive();

    public async Task WaitForMetadataAsync(TimeSpan? timeout = null, CancellationToken cancelToken = default)
    {
        var metadata = _metadata ?? _metadataLoader.LoadMetadata(_moduleSystemName);
        if (metadata == null || metadata.PostProcessed)
        {
            return;
        }

        timeout ??= TimeSpan.FromSeconds(5);
        var startedOn = DateTime.UtcNow;

        do
        {
            await Task.Delay(50, cancelToken);

            if (metadata.PostProcessed || _metadataLoader.LoadMetadata(_moduleSystemName)?.PostProcessed == true)
            {
                return;
            }
        }
        while (!cancelToken.IsCancellationRequested && DateTime.UtcNow - startedOn < timeout.Value);
    }

    public AIMetadata Metadata
    {
        get
        {
            if (_metadata == null)
            {
                _metadata = _metadataLoader.LoadMetadata(_moduleSystemName);

                // Ensure that metadata is post-processed only once.
                if (!_metadata.PostProcessed)
                {
                    // Post-process metadata asynchronously (fire-and-forget).
                    var lockHandle = AsyncLock.Keyed(BuildMetadataLockKey(_metadata));
                    // Reload from cache
                    var metadata = _metadataLoader.LoadMetadata(_moduleSystemName);
                    if (!metadata.PostProcessed)
                    {
                        PostProcessMetadataInBackground(metadata, lockHandle);
                    }
                    else
                    {
                        lockHandle.Release();
                    }
                }
            }

            return _metadata;
        }
        protected set => _metadata = value;
    }

    private void PostProcessMetadataInBackground(AIMetadata metadata, ILockHandle lockHandle)
    {
        var task = _metadataLoader.PostProcessAsync(metadata);

        if (task.IsCompleted)
        {
            try
            {
                // If already completed, update metadata immediately.
                if (task.Status == TaskStatus.RanToCompletion && task.Result != null)
                {
                    _metadata = task.Result;
                }

                _metadata.PostProcessed = true;
            }
            finally
            {
                lockHandle.Release();
            }
        }
        else
        {
            // Update cached metadata when post-processing is done.
            task.ContinueWith(t =>
            {
                try
                {
                    var result = t.Result;
                    if (result != null)
                    {
                        result.PostProcessed = true;
                        _metadata = result;
                        _metadataLoader.ReplaceMetadata(_moduleSystemName, result);
                    }
                    else
                    {
                        _metadata.PostProcessed = true;
                    }
                }
                finally
                {
                    lockHandle.Release();
                }
            });
        }
    }

    private static string BuildMetadataLockKey(AIMetadata metadata)
        => "aimetadatalock:" + metadata.ProviderId;

    public virtual AIModelCollection GetModels(AIChatTopic topic)
    {
        var outputType = topic == AIChatTopic.Image ? AIOutputType.Image : AIOutputType.Text;
        return Metadata?.MergeModels(outputType, GetPreferredModelNames(outputType));
    }

    public virtual Task<AIModelCollection> GetLiveModelsAsync(CancellationToken cancelToken = default)
        => throw new NotSupportedException();

    protected virtual string[] GetPreferredModelNames(AIOutputType outputType)
        => [];

    public virtual Task<string> ChatAsync(AIChat chat, CancellationToken cancelToken = default)
    {
        if (chat == null || !chat.HasMessages())
        {
            return Task.FromResult<string>(null);
        }

        if (chat.Topic == AIChatTopic.Image)
        {
            if (!chat.Metadata.TryGetAndConvertValue<AIImageChatContext>(KnownAIChatMetadataKeys.ImageChatContext, out var ctx) || ctx == null)
            {
                throw new AIException($"Please provide an image chat context through chat metadata \"{KnownAIChatMetadataKeys.ImageChatContext}\" for a chat of AIChatTopic.Image.");
            }

            return ImageChatAsync(chat, ctx, cancelToken);
        }
        else
        {
            return TextChatAsync(chat, cancelToken);
        }
    }

    /// <summary>
    /// Starts or continues a text-to-text AI conversation. Adds the latest answer to the chat.
    /// </summary>
    /// <returns>AI text answer.</returns>
    protected virtual Task<string> TextChatAsync(AIChat chat, CancellationToken cancelToken = default)
        => throw new NotImplementedException();

    public virtual async Task<T> GetTypedResponseAsync<T>(
        AIChat chat,
        AIResponseSchema schema,
        JsonSerializerOptions jsonOptions = null,
        CancellationToken cancelToken = default)
        where T : class
    {
        Guard.NotNull(schema);

        if (chat == null || !chat.HasMessages())
        {
            return null;
        }

        if (chat.Topic == AIChatTopic.Image)
        {
            throw new NotSupportedException($"Typed response is not supported for {nameof(AIChatTopic.Image)} chats.");
        }

        var json = await GetTypedResponseCoreAsync(chat, schema, cancelToken);
        if (json.IsEmpty())
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, jsonOptions);
        }
        catch (JsonException ex)
        {
            throw new AIException($"The AI response could not be deserialized to {typeof(T).Name}.", ex, null);
        }
    }

    protected virtual string GetDefaultTypedResponsePrompt(AIResponseSchema schema)
    {
        return @$"Return only valid JSON for the requested typed response.
            Do not include markdown, comments, explanations, or surrounding text.
            The JSON object must conform to this schema:
            {schema.SchemaJson}
            ";
    }

    /// <summary>
    /// Provider-specific implementation hook for requesting a typed AI response.
    /// Implementers override this method to configure the provider for structured JSON output (e.g., attach a JSON schema,
    /// set response format options, or add system instructions) and return the raw JSON returned by the model.
    /// </summary>
    /// <param name="chat">The AI chat containing the messages and topic.</param>
    /// <param name="schema">The response schema the AI must adhere to.</param>
    /// <returns>The raw JSON response from the AI, or an empty string if the provider returned no content.</returns>
    /// <remarks>
    /// The default implementation forwards the chat to <see cref="ChatAsync"/> and returns its string result as JSON.
    /// Override this method when the provider requires provider-specific schema handling. For example, the ChatGPT provider
    /// sets <c>ResponseTextOptions.TextFormat</c> to <c>CreateJsonSchemaFormat</c> and validates that the finish reason
    /// is <c>stop</c> before returning the model's JSON output.
    /// </remarks>
    protected virtual Task<string> GetTypedResponseCoreAsync(
        AIChat chat,
        AIResponseSchema schema,
        CancellationToken cancelToken = default)
        => ChatAsync(chat, cancelToken);

    /// <summary>
    /// Starts or continues a text-to-image AI conversation, including source image(s), to create an image.
    /// </summary>
    /// <param name="context">Context data for image generation.</param>
    /// <returns>Path of a temporary image file.</returns>
    protected virtual Task<string> ImageChatAsync(AIChat chat, AIImageChatContext context, CancellationToken cancelToken = default)
        => throw new NotImplementedException();

    public virtual IAsyncEnumerable<AIChatCompletionResponse> ChatAsStreamAsync(
        AIChat chat,
        int numAnswers,
        CancellationToken cancelToken = default)
        => throw new NotImplementedException();

    public virtual AIImageOptions GetImageOptions(string modelName)
        => new();

    public virtual Task<AIImageGenerationResult> CreateImagesAsync(IAIImageModel model, int numImages = 1, CancellationToken cancelToken = default)
        => throw new NotSupportedException();

    public virtual Task<string> AnalyzeImageAsync(MediaFile file, AIChat chat, CancellationToken cancelToken = default)
        => throw new NotSupportedException();

    #region Utilities

    /// <summary>
    /// Returns the effective tools for the given chat by intersecting the requested tools
    /// with what the resolved model actually supports.
    /// </summary>
    protected AIResponseTool GetEffectiveTools(AIChat chat)
    {
        var requested = chat.Tools;
        if (requested == AIResponseTool.None)
        {
            return AIResponseTool.None;
        }

        var modelEntry = Metadata?.GetModelById(chat.ModelName);

        // Intersect: honour only tools the model actually declares support for.
        return modelEntry != null
            ? requested & modelEntry.Tools
            : AIResponseTool.None;
    }

    protected static float? ClampTemperature(float temperature)
    {
        if (temperature == 1) return null;
        if (temperature < 0) return 0;
        if (temperature > 2) return 2;

        return (float?)Math.Round(temperature, 1);
    }

    protected virtual async Task<string> ProcessChatAsync(
        AIChat chat,
        AIProviderSettingsBase settings,
        Func<Task<AIChatCompletionResponse>> chatInquirer,
        Action<AIChatMessage[]> addMessages)
    {
        AIChatMessage answer = null;
        string continueStr = null;
        string continueHereStr = null;
        var isComplete = false;
        var maxCompletions = Math.Max(settings.MaxCompletions, 1);

        for (var i = 0; i < maxCompletions && !isComplete; i++)
        {
            var response = await chatInquirer();
            if (response == null)
            {
                // We do not expect the AI to give anything back in such a case.
                break;
            }

            chat.Usage = AITokenUsage.Add(chat.Usage, response.Usage);
            isComplete = response.FinishReason.EqualsNoCase(CompletedReason);
            //$"- {i} finish:{response.FinishReason} {response.Content.Truncate(200)}".Dump();

            if (i == 0 && isComplete)
            {
                // This is the most common case: Exact one completion response. Get out.
                chat.Assistant(response.Content);
                return response.Content;
            }

            // Token limit has been reached.
            answer ??= AIChatMessage.FromAssistant(null);
            answer.Append(response.Content);

            continueHereStr ??= T("Smartstore.AI.Prompts.ContinueHere");
            continueStr ??= T("Smartstore.AI.Prompts.PleaseContinue");

            addMessages([
                AIChatMessage.FromAssistant(response.Content + continueHereStr),
                AIChatMessage.FromUser(continueStr)]);
        }

        if (answer != null)
        {
            // Add the entire answer to the chat.
            chat.AddMessages(answer);
            return answer.ToString();
        }

        return null;
    }

    protected virtual async IAsyncEnumerable<AIChatCompletionResponse> ProcessChatAsStreamAsync(
        AIChat chat,
        AIProviderSettingsBase settings,
        int numAnswers,
        Func<int, IAsyncEnumerable<AIChatCompletionResponse>> chatInquirer,
        Action<AIChatMessage[]> addMessages)
    {
        var answers = Enumerable.Range(0, numAnswers).Select(x => AIChatMessage.FromAssistant(null)).ToArray();
        string continueStr = null;
        string continueHereStr = null;
        var isComplete = false;
        var answerIndex = 0;
        var maxCompletions = Math.Max(settings.MaxCompletions, 1);

        for (var i = 0; i < maxCompletions && !isComplete; i++)
        {
            using var psb = StringBuilderPool.Instance.Get(out var sb);

            AITokenUsage requestUsage = null;
            await foreach (var response in chatInquirer(answerIndex))
            {
                // Streaming usage is cumulative within one request. Keep only its latest snapshot.
                requestUsage = response.Usage ?? requestUsage;
                var content = response.Content;
                // Once enough answers have been collected, ignore further text but keep reading the stream
                // to receive the final usage statistics, which are captured above.
                if (!isComplete && content != null && content.Length > 0)
                {
                    // Combine each token to get the entire answer. The content must be unaltered,
                    // otherwise the continued answer(s) may be incorrect.
                    sb.Append(content);
                    //$"- {i} finish:{response.FinishReason} answerIndex:{answerIndex} {content}".Dump();

                    if (numAnswers > 1)
                    {
                        // Split if the content contains part of both the current and the next answer.
                        var parts = content.Split(AnswerSeparator);
                        for (var j = 0; j < parts.Length; ++j)
                        {
                            if (j > 0)
                            {
                                if ((answerIndex + 1) < answers.Length)
                                {
                                    // Content contains 'AnswerSeparator' at least once -> Switch to next answer.
                                    ++answerIndex;
                                }
                                else
                                {
                                    // We have enough answers.
                                    isComplete = true;
                                    break;
                                }
                            }

                            var part = parts[j];
                            if (!string.IsNullOrEmpty(part))
                            {
                                // Emit the part.
                                answers[answerIndex].Append(part);
                                yield return new AIChatCompletionResponse(part, answerIndex, response.FinishReason);
                            }
                        }
                    }
                    else
                    {
                        answers[answerIndex].Append(content);
                        yield return response;
                    }
                }

                if (response.FinishReason != null)
                {
                    //$"- {i} finish:{response.FinishReason} answerIndex:{answerIndex} {content}".Dump();
                    if (response.FinishReason == CompletedReason)
                    {
                        isComplete = true;
                    }
                    else if (response.FinishReason == ContinueReason)
                    {
                        // INFO: The AI tends to repeat itself if there are several requests within a chat.
                        // This can be largely avoided by marking at the end of the previous answer where to continue.
                        continueHereStr ??= T("Smartstore.AI.Prompts.ContinueHere");
                        sb.Append(continueHereStr);
                        break;
                    }
                }
            }

            chat.Usage = AITokenUsage.Add(chat.Usage, requestUsage);

            // Do not waste tokens. Add only the part of the current request to the history, not the entire answer.
            addMessages([AIChatMessage.FromAssistant(sb.ToString())]);

            if (!isComplete)
            {
                continueStr ??= T("Smartstore.AI.Prompts.PleaseContinue");
                addMessages([AIChatMessage.FromUser(continueStr)]);
            }
        }

        // Add the entire answer to the chat.
        chat.AddMessages(answers);
    }

    /// <summary>
    /// Creates a temporary image file from <paramref name="imageData"/> in <paramref name="tempDirectory"/>.
    /// </summary>
    /// <param name="imageData">AI image data.</param>
    /// <param name="tempDirectory">Directory where to create the temp file.</param>
    /// <param name="mimeType">Mime type of the AI image. "png" if <c>null</c>.</param>
    /// <returns>Temp file or <c>null</c> if the file cannot be created.</returns>
    protected virtual async Task<IFile> CreateTempImageFileAsync(
        BinaryData imageData,
        IDirectory tempDirectory,
        string mimeType = null,
        CancellationToken cancelToken = default)
    {
        Guard.NotNull(tempDirectory);

        if (imageData == null || imageData.IsEmpty)
        {
            return null;
        }

        var extension = MimeTypes.MapMimeTypeToExtension(mimeType).OrDefault("png");
        var fileName = Path.GetRandomFileName() + '.' + extension;
        var path = PathUtility.Join(tempDirectory.SubPath, fileName);

        using var imageStream = imageData.ToStream();
        var file = await tempDirectory.FileSystem.CreateFileAsync(path, imageStream, true, cancelToken);
        if (file?.Exists == true)
        {
            return file;
        }

        return null;
    }

    #endregion
}
