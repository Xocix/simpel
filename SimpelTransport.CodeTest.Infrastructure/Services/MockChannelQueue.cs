using SimpelTransport.CodeTest.Application.Dto;
using SimpelTransport.CodeTest.Application.Interfaces;
using System.Threading.Channels;

namespace SimpelTransport.CodeTest.Infrastructure.Services;

public class MockChannelQueue : IMessageQueue
{
    private readonly Channel<OrderMessageDto> _channel =
        Channel.CreateUnbounded<OrderMessageDto>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = true
            });

    public async Task<OrderMessageDto?> ReceiveMessageAsync()
    {
        return await _channel.Reader.ReadAsync();
    }

    public async Task SendMessageAsync(OrderMessageDto message)
    {
        await _channel.Writer.WriteAsync(message);
    }
}

