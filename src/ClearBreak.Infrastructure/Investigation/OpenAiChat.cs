using System.ClientModel;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace ClearBreak.Infrastructure.Investigation;

public static class OpenAiChat
{
    public static IChatClient Create(string model, string apiKey, string endpoint)
    {
        var chat = new ChatClient(
            model,
            new ApiKeyCredential(apiKey),
            new OpenAIClientOptions { Endpoint = new Uri(endpoint) });
        return chat.AsIChatClient();
    }
}
