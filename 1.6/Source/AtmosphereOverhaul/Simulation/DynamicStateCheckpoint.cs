using System;
using System.Collections.Generic;

namespace AtmosphereOverhaul.Simulation
{
    // Snapshot the named mutation set, including array identity and exact
    // represented floating point bits. No automatic commit, no full-tick claim.
    internal sealed class DynamicStateCheckpoint
    {
        private readonly List<Action> restore = new List<Action>();
        private readonly List<Func<bool>> same = new List<Func<bool>>();
        internal static bool Equal<T>(T[] a,T[] b)
        {
            if(a==null||b==null)return a==b;
            if(a.Length!=b.Length)return false;
            // Compare the actual byte representation using the RW17 CoreCLR
            // memory comparison path. Unlike floating-point value equality this
            // distinguishes signed zero and NaN payloads. No copies or unsafe code.
            if(typeof(T)==typeof(float))
            {
                var x=(float[])(object)a; var y=(float[])(object)b;
                return System.MemoryExtensions.SequenceEqual<byte>(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<float>)x),
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<float>)y));
            }
            else if(typeof(T)==typeof(double))
            {
                var x=(double[])(object)a; var y=(double[])(object)b;
                return System.MemoryExtensions.SequenceEqual<byte>(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<double>)x),
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<double>)y));
            }
            else if(typeof(T)==typeof(int))
            {
                return System.MemoryExtensions.SequenceEqual<int>(
                    (ReadOnlySpan<int>)(int[])(object)a,(ReadOnlySpan<int>)(int[])(object)b);
            }
            else if(typeof(T)==typeof(bool))
            {
                // Value equality, not a new raw-byte contract for bool.
                return System.MemoryExtensions.SequenceEqual<bool>(
                    (ReadOnlySpan<bool>)(bool[])(object)a,(ReadOnlySpan<bool>)(bool[])(object)b);
            }
            else
            {
                var comparer=EqualityComparer<T>.Default;
                for(int i=0;i<a.Length;i++)
                    if(!comparer.Equals(a[i],b[i]))return false;
            }
            return true;
        }
        internal void ArraySlot<T>(Func<T[]> get,Action<T[]> set=null)
        {
            var original=get();var copy=original==null?null:(T[])original.Clone();
            restore.Add(()=>{
                if(set!=null)set(original);
                if(!ReferenceEquals(get(),original))throw new InvalidOperationException("Dynamic checkpoint: array identity changed");
                if(original!=null)Array.Copy(copy,original,copy.Length);
            });
            same.Add(()=>ReferenceEquals(get(),original)&&Equal(get(),copy));
        }
        internal void Scalar<T>(Func<T> get,Action<T> set)
        {
            T old=get();restore.Add(()=>set(old));same.Add(()=>EqualityComparer<T>.Default.Equals(get(),old));
        }
        internal bool Matches()
        { foreach(var check in same)if(!check())return false;return true; }
        internal void Restore()
        {
            var errors=new List<Exception>();
            for(int i=restore.Count-1;i>=0;i--)try{restore[i]();}catch(Exception e){errors.Add(e);}
            if(!Matches())errors.Add(new InvalidOperationException("Dynamic checkpoint: restoration mismatch"));
            if(errors.Count!=0)throw new AggregateException("Dynamic checkpoint: rollback failed",errors);
        }
    }
}
