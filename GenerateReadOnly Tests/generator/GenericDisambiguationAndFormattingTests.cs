using NUnit.Framework;

namespace readOnly.generator;

internal class GenericDisambiguationAndFormattingTests {
  [Test]
  public void TestConstructedGenericParentsWithIndexersRefReadonlyAndParamsCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IA<T> {
          T this[int i] { get; set; }
          ref readonly int RefProp { get; }
          [Const]
          T? Combine(T? item, string? tag = null, params int[] extra);
        }

        [GenerateReadOnly]
        public partial interface IB<T> {
          T this[int i] { get; set; }
          ref readonly int RefProp { get; }
          [Const]
          T? Combine(T? item, string? tag = null, params int[] extra);
        }

        [GenerateReadOnly]
        public partial interface ICombined<T> : IA<T>, IB<T>;

        [GenerateReadOnly]
        public partial interface IChild : ICombined<IChild>;

        [GenerateReadOnly]
        public partial interface ITopIndexer<TSelf> where TSelf : ITopIndexer<TSelf> {
          TSelf this[int index] { get; set; }
        }

        [GenerateReadOnly]
        public partial interface ITopIndexer : ITopIndexer<ITopIndexer>;

        [GenerateReadOnly]
        public partial interface ISubIndexer : ITopIndexer, ITopIndexer<ISubIndexer>;
        """);
  }

  [Test]
  public void TestInternalOverlappingInterfacesAndClassesDisambiguateCleanly() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        internal partial interface ILeft {
          int Value { get; set; }
          [Const]
          int Compute();
        }

        [GenerateReadOnly]
        internal partial interface IRight {
          int Value { get; set; }
          [Const]
          int Compute();
        }

        [GenerateReadOnly]
        internal partial class CombinedImpl : ILeft, IRight {
          public int Value { get; set; }
          [Const]
          public int Compute() => 7;
        }
        """);
  }

  [Test]
  public void TestCovariantGenericInterfaceCollisionCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IBox<out T> {
          [Const]
          T Unwrap();
        }

        [GenerateReadOnly]
        public partial interface IBaseBox {
          [Const]
          IBox<IBaseBox> Make();
        }

        [GenerateReadOnly]
        public partial interface IDerivedBox : IBaseBox {
          [Const]
          new IBox<IDerivedBox> Make();
        }

        [GenerateReadOnly]
        public partial class BoxHost : IDerivedBox {
          [Const]
          public IBox<IDerivedBox> Make() => null!;
        }

        public static class BoxConsumer {
          public static void Check(BoxHost host) {
            IReadOnlyBoxHost ro = host;
            IBaseBox baseBox = host;
            _ = ro.Make();
            _ = baseBox.Make();
          }
        }
        """);
  }

  [Test]
  public void TestExtendedNumericAndControlCharacterDefaultValuesCompile() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """"
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IDefaults {
          [Const]
          void Accept(
              long l = -42L,
              ulong ul = 42UL,
              uint ui = 7U,
              float ninf = float.NegativeInfinity,
              double dnan = double.NaN,
              double dninf = double.NegativeInfinity,
              string escaped = "a\0b\ac\bd\fe\rf\vg\u001B",
              char nul = '\0');
        }
        """");
  }

  [Test]
  public void TestKeepMutableTypeReturnTypeOnConstructedGenericCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IMatrix<[KeepMutableType] TMutable, TReadOnly>
            where TMutable : IMatrix<TMutable, TReadOnly>, TReadOnly
            where TReadOnly : IReadOnlyMatrix<TMutable, TReadOnly> {
          [Const]
          new TMutable Clone();

          [Const]
          new TMutable CloneAndAdd(TReadOnly other);
        }

        [GenerateReadOnly]
        public partial interface IMatrix4x4
            : IMatrix<IMatrix4x4, IReadOnlyMatrix4x4> {
          [Const]
          new IMatrix4x4 CloneAndTranspose();
        }
        """);
  }

  [Test]
  public void TestDirectReadOnlyCrtpHierarchyWithOutAndParamsArrayCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using System;
        using System.Collections.Generic;
        using readOnly;

        namespace foo.bar;

        using GMSysIoObj =
            IReadOnlyTreeIoObject<ISystemIoObject, ISystemDirectory, ISystemFile,
                string>;
        using GMSysDir =
            IReadOnlyTreeDirectory<ISystemIoObject, ISystemDirectory, ISystemFile,
                string>;
        using GMSysFile =
            IReadOnlyTreeFile<ISystemIoObject, ISystemDirectory, ISystemFile,
                string>;

        [GenerateReadOnly]
        public partial interface ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            : IEquatable<TIoObject>
            where TIoObject : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TDirectory : ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            where TFile : ITreeFile<TIoObject, TDirectory, TFile, TFileType> {
          string FullPath { get; }
          ReadOnlySpan<char> Name { get; }
          [Const]
          TDirectory AssertGetParent();
          [Const]
          bool TryGetParent(out TDirectory parent);
          [Const]
          IEnumerable<TDirectory> GetAncestry();
        }

        [GenerateReadOnly]
        public partial interface ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TIoObject : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TDirectory : ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            where TFile : ITreeFile<TIoObject, TDirectory, TFile, TFileType> {
          [Const]
          TFile AssertGetExistingFile(ReadOnlySpan<char> path);
          [Const]
          IEnumerable<TFile> GetExistingFiles();
          [Const]
          bool TryToGetExistingFileWithFileType(
              string pathWithoutExtension,
              out TFile outFile,
              params TFileType[] fileTypes);
        }

        [GenerateReadOnly]
        public partial interface ITreeFile<TIoObject, TDirectory, TFile, TFileType>
            : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TIoObject : ITreeIoObject<TIoObject, TDirectory, TFile, TFileType>
            where TDirectory : ITreeDirectory<TIoObject, TDirectory, TFile, TFileType>
            where TFile : ITreeFile<TIoObject, TDirectory, TFile, TFileType> {
          string FileType { get; }
        }

        [GenerateReadOnly]
        public partial interface ITreeIoObject
            : ITreeIoObject<ITreeIoObject, ITreeDirectory, ITreeFile, string>;

        [GenerateReadOnly]
        public partial interface ITreeDirectory
            : ITreeIoObject,
              ITreeDirectory<ITreeIoObject, ITreeDirectory, ITreeFile, string>;

        [GenerateReadOnly]
        public partial interface ITreeFile
            : ITreeIoObject,
              ITreeFile<ITreeIoObject, ITreeDirectory, ITreeFile, string>;

        [GenerateReadOnly]
        public partial interface ISystemIoObject : ITreeIoObject, GMSysIoObj {
          bool Exists { get; }
        }

        [GenerateReadOnly]
        public partial interface ISystemDirectory
            : ISystemIoObject, ITreeDirectory, GMSysDir {
          bool Create();
        }

        [GenerateReadOnly]
        public partial interface ISystemFile
            : ISystemIoObject, ITreeFile, GMSysFile {
          bool Delete();
        }

        public sealed class SysDir : ISystemDirectory {
          public string FullPath => "";
          public ReadOnlySpan<char> Name => default;
          public bool Exists => true;
          public bool Create() => true;
          public ISystemDirectory AssertGetParent() => this;
          public bool TryGetParent(out ISystemDirectory parent) {
            parent = this;
            return true;
          }
          public IEnumerable<ISystemDirectory> GetAncestry() => [];
          public ISystemFile AssertGetExistingFile(ReadOnlySpan<char> path) => null!;
          public IEnumerable<ISystemFile> GetExistingFiles() => [];
          public bool TryToGetExistingFileWithFileType(
              string pathWithoutExtension,
              out ISystemFile outFile,
              params string[] fileTypes) {
            outFile = null!;
            return false;
          }
          public bool Equals(ITreeIoObject? other) => false;
          public bool Equals(IReadOnlyTreeIoObject? other) => false;
        }
        """);
  }

  [Test]
  public void TestGenericCollectionWithBuiltInSetTupleBridgesEnumerableCompiles() {
    ReadOnlyGeneratorTestUtil.AssertCompilesWithGenerated(
        """
        using System.Collections;
        using System.Collections.Generic;
        using readOnly;

        namespace foo.bar;

        [GenerateReadOnly]
        public partial interface IMyCollection<out T> : IEnumerable<T> {
          new int Count { get; }
          void Clear();
        }

        [GenerateReadOnly]
        public partial interface ISetDict<TKey, TValue>
            : IMyCollection<(TKey Key, ISet<TValue> Value)> {
          new ISet<TValue> this[TKey key] { get; }
          void Add(TKey key, TValue value);
        }

        public sealed class SetDict<TKey, TValue> : ISetDict<TKey, TValue>
            where TKey : notnull {
          private readonly Dictionary<TKey, ISet<TValue>> impl_ = new();
          public int Count => this.impl_.Count;
          public void Clear() => this.impl_.Clear();
          public ISet<TValue> this[TKey key] => this.impl_[key];
          public void Add(TKey key, TValue value) {}
          IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
          public IEnumerator<(TKey Key, ISet<TValue> Value)> GetEnumerator() {
            foreach (var kv in this.impl_) {
              yield return (kv.Key, kv.Value);
            }
          }
        }
        """);
  }
}
