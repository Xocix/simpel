using Microsoft.EntityFrameworkCore;
using SimpelTransport.CodeTest.Application.Dto;
using SimpelTransport.CodeTest.Application.Interfaces;
using SimpelTransport.CodeTest.Domain.Entities;
using SimpelTransport.CodeTest.Infrastructure.Contexts;
using SimpelTransport.CodeTest.Infrastructure.Services;
using SimpelTransport.CodeTest.Workers;
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDbContext<MyDbContext>(options => options.UseInMemoryDatabase("TestDb"), ServiceLifetime.Scoped);
builder.Services.AddSingleton<IMessageQueue, MockChannelQueue>();
//builder.Services.AddSingleton<IMessageQueue, MockQueue>();
builder.Services.AddHostedService<OrderWorker>();

var host = builder.Build();

const int TEST_ORDER_ID = 1;

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MyDbContext>();
    var queue = scope.ServiceProvider.GetRequiredService<IMessageQueue>();

    var order = new Order { Id = TEST_ORDER_ID, Details = "Test Order", Price = 150m, Status = "Pending" };
    db.Orders.Add(order);
    db.SaveChanges();

    //await queue.SendMessageAsync(new OrderMessageDto(order.Id));

    _ = Task.Delay(5000).ContinueWith(async t => await queue.SendMessageAsync(new OrderMessageDto(order.Id)));
}

var optionsBuilder = new DbContextOptionsBuilder<MyDbContext>();
optionsBuilder.UseInMemoryDatabase("TestDb");
await using var freshContext = new MyDbContext(optionsBuilder.Options);

var orderToUpdate = await freshContext.Orders.FindAsync(TEST_ORDER_ID);
orderToUpdate!.Price = 200m;

await freshContext.SaveChangesAsync();

Console.WriteLine($"Admin updated price to {orderToUpdate.Price}");

Console.WriteLine("Worker started.");

await host.RunAsync();
