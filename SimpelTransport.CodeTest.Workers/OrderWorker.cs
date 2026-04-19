using SimpelTransport.CodeTest.Application.Interfaces;
using SimpelTransport.CodeTest.Infrastructure.Contexts;

namespace SimpelTransport.CodeTest.Workers;

public class OrderWorker(IMessageQueue queue, IServiceScopeFactory serviceScopeFactory) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var message = await queue.ReceiveMessageAsync();

            if (message == null)
            {
                Console.WriteLine("There are no messages");
                continue;
            }

            await using var scope = serviceScopeFactory.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<MyDbContext>();

            var order = await dbContext.Orders.FindAsync([message.OrderId], cancellationToken);

            if (order == null)
            {
                throw new Exception("Order does not exist!");
            }

            // Alot of complex business logic here, but we will just check the status for simplicity

            order.Status = "Finished";

            await dbContext.SaveChangesAsync(cancellationToken);

            if (order is { Status: "Pending" })
            {
                await queue.SendMessageAsync(message);
                continue;
            }

            Console.WriteLine($"Processed order {message.OrderId} with price {order.Price}");
        }
    }
}