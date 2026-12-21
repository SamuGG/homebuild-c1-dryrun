// The web app runs on more than one task behind a load balancer without sticky sessions. A circuit's negotiate
// request and its WebSocket could reach different tasks, and the circuit would never connect. WebSockets only, with
// no negotiate request, keeps a whole circuit on one task (ASP.NET Core SignalR: "Hosting and scaling").
const webSockets = 1; // signalR.HttpTransportType.WebSockets
Blazor.start({
  circuit: {
    configureSignalR: builder => builder.withUrl("_blazor", { skipNegotiation: true, transport: webSockets }),
  },
});
