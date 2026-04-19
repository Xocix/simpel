## Order Worker Context Report

### Identifying and reproducing the issue

The issue outline: Order was created -> Administrator updates the price in the database -> Order was processed with the initial price, not the updated

The issue was in the service lifetime setup of the DbContext. Because the lifetime was set to Singleton, when the order entity was created it started to be tracked in the identity map. Then in the worker, FindAsync doesn't query from the database again and uses the order from the identity map from memory. That is why if the administrator updated the order it still was processed with the old price.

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
