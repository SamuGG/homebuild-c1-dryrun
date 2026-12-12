using Amazon.CDK;

using Constructs;

namespace Infra;

// C12 Lab 1: the stacks staging needs beyond dev's, empty for now. Lab 2 fills Network and Data, Lab 3 Compute.
// Dev doesn't get them: its apps run on this machine under the AppHost.

#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class NetworkStack(Construct scope, string id, IStackProps props) : Stack(scope, id, props);

public sealed class DataStack(Construct scope, string id, IStackProps props) : Stack(scope, id, props);

public sealed class ComputeStack(Construct scope, string id, IStackProps props) : Stack(scope, id, props);
#pragma warning restore CA1711