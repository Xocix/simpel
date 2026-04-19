## Order Worker Context Report

### Identifying and reproducing the issue

The issue outline: Order was created -> Administrator updates the price in the database -> Order was processed with the initial price, not the updated

The issue was in the service lifetime setup of the DbContext. Because the lifetime was set to Singleton, when the order entity was created it started to be tracked in the change tracker. Then in the worker, FindAsync doesn't query from the database again and uses the order from the change tracker from memory. That is why if the administrator updated the order it still was processed with the old price.

To reproduce the issue I had to make some updates to the code.
First I updated the worker to update the status so the message doesn't get re-queued and updated the console output to include the price.

```csharp
order.Status = "Finished";

await dbContext.SaveChangesAsync(cancellationToken);

if (order is { Status: "Pending" })
{
    await queue.SendMessageAsync(message);
    continue;
}

Console.WriteLine($"Processed order {message.OrderId} with price {order.Price}");
```

To simulate the flow of admin updating the price in the database I used a fresh MyDbContext since the direct update to the database would not use the main singleton MyDbContext where the order was created. I also added an output to the console to see that the operation did execute, with the new price.

```csharp
var optionsBuilder = new DbContextOptionsBuilder<MyDbContext>();
optionsBuilder.UseInMemoryDatabase("TestDb");
await using var freshContext = new MyDbContext(optionsBuilder.Options);

var orderToUpdate = await freshContext.Orders.FindAsync(TEST_ORDER_ID);
orderToUpdate!.Price = 200m;

await freshContext.SaveChangesAsync();

Console.WriteLine($"Admin updated price to {orderToUpdate.Price}");
```

The console output was:

```log
info: Microsoft.EntityFrameworkCore.Update[30100]
      Saved 1 entities to in-memory store.
Admin updated price to 200
Worker started.
info: Microsoft.EntityFrameworkCore.Update[30100]
      Saved 1 entities to in-memory store.
Processed order 1 with price 150
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: Microsoft.Hosting.Lifetime[0]
      Content root path: D:\Projects\simpel\SimpelTransport.CodeTest.Workers
```
The important parts are:

Admin updated price to 200
Processed order 1 with price 150

### Fixing the issue

To fix the issue I have to update the lifetime of MyDbContext to be scoped. 

```csharp
builder.Services.AddDbContext<MyDbContext>(options => options.UseInMemoryDatabase("TestDb"), ServiceLifetime.Scoped);
```

And because the OrderWorker is a Singleton I have to inject IServiceScopeFactory instead of the MyDbContext and create a new scope for each message.


```csharp
public class OrderWorker(IMessageQueue queue, IServiceScopeFactory serviceScopeFactory) : BackgroundService
...
await using var scope = serviceScopeFactory.CreateAsyncScope();
var dbContext = scope.ServiceProvider.GetRequiredService<MyDbContext>();

var order = await dbContext.Orders.FindAsync([message.OrderId], cancellationToken);
...
```

With these changes the output looks like this:
```log
info: Microsoft.EntityFrameworkCore.Update[30100]
      Saved 1 entities to in-memory store.
Admin updated price to 200
Worker started.
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: Microsoft.Hosting.Lifetime[0]
      Content root path: D:\Projects\simpel\SimpelTransport.CodeTest.Workers
info: Microsoft.EntityFrameworkCore.Update[30100]
      Saved 1 entities to in-memory store.
Processed order 1 with price 200
```

The important part to show the fix:

Admin updated price to 200
Processed order 1 with price 200

### Suggestions for additional improvment

#### Constant message polling

When I analyzed the solution I saw that the background worker is running non stop and is always asking for messages. If there are none it will just continue to ask.
This was at first strange to me, every ask takes up resources and that's something that I wanted to optimize.

The setup is a simplified simulation and I don't know anything about the real system so for my suggestions I will give 3 scenarios with some assumptions for each.

##### Scenario 1 - AWS Lambda

For this scenario I assumed that the majority of traffic happens during European time zone working hours since the main business region is Sweden. This means that during the night or outside of working hours for those time zones which are close together the amount of orders will drop significantly.

With the current approach the background worker will work as hard even though it will just result with 0 messages and a loop most of the time.

If we use a serverless function for processing orders instead of the background worker, it will be started and used only when a message is received. This would reduce the cost to nearly 0 during those times where order frequency drops. Or you can say that it would always be the exact number of times as the orders. This will eliminate polling and be scalable automatically.

The problems with this: 
 - If there are a lot of orders processed at once, having that much database connections open would be a problem that needs to be addressed.
 - If processing orders takes a lot of time we are in danger to hit the max processing time.

In my previous experience I have only used Azure Functions which definitely have their differences but the main advantages and probles are similar. With Azure Functions you can directly trigger a function from a message from the Azure Service Bus. I think this can be achieved with SQS and Lambda as well.

##### Scenario 2 - Hangfire jobs

If the background worker is not being deployed as a separate service, running background jobs with Hangfire could bring some benefits.

Instead of using SQS for messaging the BackgroundWorker we can set up a background job to run when the order is saved in the database, within the same transaction. I am not saying that this can fully replace the messaging system, but just for this operation we will not need to use it.

The problem with this:
 - If there are a lot of orders at the same time, this would not be a good idea. Hangfire uses the database to persist information about the jobs and with a high load of orders the database can be overwhelmed.
 - If you want to deploy Hangfire as a separate worker it still has to share the job storage with the API which breaks the microservice architecture.

I wanted to include this as an idea since I used it in the past for smaller background tasks. This may not be a suitable suggestion for order processing but it may give you a better view of what I used in the past.

##### Scenario 3 - Background Worker with updates

The advantages of current approach with the background worker is that it can relieably handle a high volume of constant traffic. It also gives us a lot of manual control. If there are a lot of requests all the time, starting a new serverless function can end up more expensive. Also there is a startup time for serverless functions, and the background worker is started and "hot" all the time.

Now as mentioned before I think the current worker implementation can be improved.

Since we are simulating using SQS and are always asking if there are messages I was looking for a way to limit the amount of time we have to ask. This would reduce the number of requests which would reduce costs and cpu usage.

The idea is to use long polling. Send one request and wait for a specified time for a response. This can be set up with WaitTimeSeconds setting on SQS.

The improvment would be:
 - Worker asks if there are messages -> it waits for the response -> time is up -> send a new request and repeat the cycle.
   - This way we only ask for messages every X seconds and reduce the amount of sent requests
 - Worker asks if there are messages -> it waits for the response -> a message is received -> work on the message immediately when it's received
   - We used only 1 request and still processed the message even though it was not immediately there

I simulated this approach using Channels with the MockChannelQueue class. A channel is basically a queue which works as a producer-consumer model.

My implementation:

```csharp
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
```

It just implements the IMessageQueue interface but uses a Channel instead of a ConcurrentQueue.
This allows us to asynchronously wait for a message to be received without changing how the OrderWorker works.

In the worker I only added a log to see what the difference is in the if (message == null) block.
To test this I left the old MockQueue commented and added a delay for sending the message. 

With the old implementation it constantly writes logs that there are no messages, and the one time the order is processed. With the new implementation it only logs when the order is processed and waits for more.

This is not the full simulation of LongPolling since I didn't put the limit for the waiting. It will be more similar to how Azure Service Bus Works because it pushes messages to the listener.


