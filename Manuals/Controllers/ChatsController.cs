namespace Manuals.Controllers;

using System.Security.Claims;
using System.Text.Json;
using Manuals.Models;
using Manuals.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;
using static System.Net.Mime.MediaTypeNames.Text;
using static Microsoft.AspNetCore.Http.StatusCodes;

[ApiController]
[Route(ChatsController.RouteTemplate)]
[Authorize(nameof(Manuals))]
public sealed class ChatsController : ControllerBase
{
    internal const string RouteTemplate = "[controller]";

    internal const string MergePatchContentType = "application/merge-patch+json";

    internal const string SseDoneToken = "[DONE]";

    internal const string SseDataPrefix = "data: ";

    internal const string SseEventTerminator = "\n\n";

    internal const string SseDoneEvent = $"{SseDataPrefix}{SseDoneToken}{SseEventTerminator}";

    private const string ChatTemplate = "{chatId:guid}";

    private const string MessagesTemplate = ChatTemplate + "/messages";

    private const string StreamTemplate = MessagesTemplate + "/stream";

    private const string TitleRequired = "Title is required.";

    private const string InputRequired = "Input is required.";

    private readonly IChatsService _chatsService;

    public ChatsController(IChatsService chatsService)
    {
        _chatsService = chatsService;
    }

    private string UserId =>
        User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? throw new InvalidOperationException($"Missing '{JwtRegisteredClaimNames.Sub}' claim.");

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<Chat>>(Status200OK)]
    public async Task<IActionResult> GetChatsAsync(CancellationToken cancellationToken)
    {
        var chats = await _chatsService.GetChatsAsync(UserId, cancellationToken);
        return Ok(chats);
    }

    [HttpGet(ChatTemplate)]
    [ProducesResponseType<Chat>(Status200OK)]
    [ProducesResponseType(Status404NotFound)]
    public async Task<IActionResult> GetChatAsync(Guid chatId, CancellationToken cancellationToken)
    {
        try
        {
            var chat = await _chatsService.GetChatAsync(UserId, chatId, cancellationToken);
            return Ok(chat);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet(MessagesTemplate)]
    [ProducesResponseType<IReadOnlyList<ChatHistoryMessage>>(Status200OK)]
    [ProducesResponseType(Status404NotFound)]
    public async Task<IActionResult> GetChatMessagesAsync(Guid chatId, CancellationToken cancellationToken)
    {
        try
        {
            var messages = await _chatsService.GetChatMessagesAsync(UserId, chatId, cancellationToken);
            return Ok(messages);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    [ProducesResponseType<Chat>(Status201Created)]
    public async Task<IActionResult> PostChatAsync(CancellationToken cancellationToken)
    {
        var chat = await _chatsService.CreateChatAsync(UserId, cancellationToken);
        return CreatedAtAction(nameof(GetChatAsync), new { chatId = chat.ChatId }, chat);
    }

    [HttpPatch(ChatTemplate)]
    [Consumes(MergePatchContentType)]
    [ProducesResponseType(Status204NoContent)]
    [ProducesResponseType(Status400BadRequest)]
    [ProducesResponseType(Status404NotFound)]
    public async Task<IActionResult> PatchChatAsync(Guid chatId, [FromBody] ChatPatchRequest patch, CancellationToken cancellationToken)
    {
        if (IsNullOrWhiteSpace(patch.Title))
        {
            ModelState.AddModelError(nameof(patch.Title), TitleRequired);
            return BadRequest(ModelState);
        }

        try
        {
            await _chatsService.UpdateChatTitleAsync(UserId, chatId, patch.Title, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpDelete(ChatTemplate)]
    [ProducesResponseType(Status204NoContent)]
    [ProducesResponseType(Status404NotFound)]
    public async Task<IActionResult> DeleteChatAsync(Guid chatId, CancellationToken cancellationToken)
    {
        try
        {
            await _chatsService.DeleteChatAsync(UserId, chatId, cancellationToken);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost(MessagesTemplate)]
    [ProducesResponseType<ChatResponse>(Status200OK)]
    [ProducesResponseType(Status400BadRequest)]
    [ProducesResponseType(Status404NotFound)]
    public async Task<IActionResult> PostMessageAsync(Guid chatId, [FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (IsNullOrWhiteSpace(request.Input))
        {
            ModelState.AddModelError(nameof(request.Input), InputRequired);
            return BadRequest(ModelState);
        }

        try
        {
            var response = await _chatsService.CompleteChatAsync(UserId, chatId, request.Input, cancellationToken);
            return Ok(new ChatResponse(response.OutputText, response.ChatId));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost(StreamTemplate)]
    [Produces(EventStream)]
    [ProducesResponseType(Status400BadRequest)]
    [ProducesResponseType(Status404NotFound)]
    public async Task PostMessageStreamAsync(Guid chatId, [FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (IsNullOrWhiteSpace(request.Input))
        {
            Response.StatusCode = Status400BadRequest;
            return;
        }

        try
        {
            HttpContext.Features.GetRequiredFeature<IHttpResponseBodyFeature>().DisableBuffering();
            Response.ContentType = EventStream;

            await foreach (var delta in _chatsService.StreamChatAsync(UserId, chatId, request.Input, cancellationToken))
            {
                await Response.WriteAsync(SseDeltaEvent(delta), cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
            }

            await Response.WriteAsync(SseDoneEvent, cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            Response.StatusCode = Status404NotFound;
        }
    }

    internal static string SseDeltaEvent(string delta) =>
        $"{SseDataPrefix}{JsonSerializer.Serialize(new { delta = new { content = delta } })}{SseEventTerminator}";
}
