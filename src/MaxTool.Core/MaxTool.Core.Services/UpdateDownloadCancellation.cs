using System;
using System.Threading;

namespace MaxTool.Core.Services;

/// <summary>只拥有安装包下载阶段的取消；不接触已启动的安装程序。</summary>
public sealed class UpdateDownloadCancellation
{
    private readonly object _gate = new();
    private CancellationTokenSource? _active;
    private long _transactionId;

    public void Begin(long transactionId, CancellationTokenSource source)
    {
        lock (_gate)
        {
            if (_active != null) throw new InvalidOperationException("另一下载仍未结束");
            _active = source;
            _transactionId = transactionId;
        }
    }

    public bool TryCancel(long transactionId)
    {
        lock (_gate)
        {
            if (_active == null || transactionId != _transactionId) return false;
            _active.Cancel();
            return true;
        }
    }

    public void SealForInstaller(long transactionId, CancellationTokenSource source)
    {
        lock (_gate)
        {
            if (_transactionId != transactionId || !ReferenceEquals(source, _active))
                throw new InvalidOperationException("下载事务已变更，未启动安装程序");
            source.Token.ThrowIfCancellationRequested();
            _active = null;
        }
    }

    public void End(CancellationTokenSource source)
    {
        lock (_gate)
            if (ReferenceEquals(source, _active)) _active = null;
    }
}
