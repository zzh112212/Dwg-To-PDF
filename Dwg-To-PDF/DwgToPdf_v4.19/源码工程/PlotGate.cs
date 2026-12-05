using System;
using System.Threading;

namespace DwgToPdf.Batch
{
    /// <summary>v4.19 修订版：加权并发闸门（动态并发的执行体）。
    /// 固定**总槽位**，每个出图任务按权重申请 1~N 个槽，出了槽才能启动 accoreconsole。
    ///   · 小图纸权重 1 → 最多可同时跑「总槽位」张
    ///   · 大图纸权重 = 总槽位/8 → 同时只剩 8 张（等效并发锁死经验库基线）
    /// 为什么不用 SemaphoreSlim：它只能按 1 计数，表达不了「一个任务占两个槽」。
    /// 为什么不用双池（轻池 16 路 + 重池 8 路）：两池相加会到 24 路，总并发失控。</summary>
    internal sealed class WeightedGate
    {
        private readonly object _lock = new object();
        private readonly int _slots;
        private int _used;
        private int _peak;

        public WeightedGate(int slots)
        {
            _slots = slots < 1 ? 1 : slots;
        }

        /// <summary>总槽位数。</summary>
        public int Slots { get { return _slots; } }

        /// <summary>观测到的同时占用峰值（日志用）。</summary>
        public int PeakUsed { get { lock (_lock) { return _peak; } } }

        /// <summary>当前已占用槽位数（日志/自测用）。</summary>
        public int Used { get { lock (_lock) { return _used; } } }

        /// <summary>申请 weight 个槽位；等待期间每 200ms 检查一次取消。
        /// 返回 false 只代表「被取消」，调用方据此退出而不是当失败处理。</summary>
        public bool Acquire(int weight, Func<bool> isCancelled)
        {
            if (weight < 1) weight = 1;
            if (weight > _slots) weight = _slots;
            lock (_lock)
            {
                while (true)
                {
                    if (_used + weight <= _slots)
                    {
                        _used += weight;
                        if (_used > _peak) _peak = _used;
                        return true;
                    }
                    if (isCancelled != null && isCancelled()) return false;
                    Monitor.Wait(_lock, 200);
                }
            }
        }

        /// <summary>归还槽位（必须与 Acquire 的 weight 一致，否则会饿死其他 worker）。</summary>
        public void Release(int weight)
        {
            if (weight < 1) weight = 1;
            if (weight > _slots) weight = _slots;
            lock (_lock)
            {
                _used -= weight;
                if (_used < 0) _used = 0;
                Monitor.PulseAll(_lock);
            }
        }
    }
}
