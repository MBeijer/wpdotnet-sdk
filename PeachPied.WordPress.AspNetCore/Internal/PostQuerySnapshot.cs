using System.Collections.Generic;
using Pchp.Core;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal sealed record PostQuerySnapshot(KeyValuePair<IntStringKey, PhpValue>[] Fields, long Found, long Pages);
