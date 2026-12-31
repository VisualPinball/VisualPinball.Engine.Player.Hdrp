// Visual Pinball Engine - HDRP Player
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace VisualPinball.Engine.Player.Hdrp.Tests
{
	/// <summary>A build that isn't Windows x64 goes without the XR loader, and the project has it back afterwards.</summary>
	public sealed class VpeXrBuildGuardTests
	{
		private const string Path = "Assets/VpeXrBuildGuardTests.asset";

		// the guard is in the project's predefined editor assembly, which a test assembly can't reference
		private static readonly Type Guard = Type.GetType("VisualPinball.Engine.Player.Hdrp.Editor.VpeXrBuildGuard, Assembly-CSharp-Editor", true);

		private XRManagerSettings _manager;
		private XRLoader _loader;

		private static object Call(string method, params object[] args)
			=> Guard.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);

		[SetUp]
		public void SetUp()
		{
			_manager = ScriptableObject.CreateInstance<XRManagerSettings>();
			_loader = ScriptableObject.CreateInstance<OpenXRLoaderNoPreInit>();
			AssetDatabase.CreateAsset(_manager, Path);
			AssetDatabase.AddObjectToAsset(_loader, _manager);
			Assert.That(_manager.TrySetLoaders(new List<XRLoader> { _loader }), Is.True);
			EditorUtility.SetDirty(_manager);
			AssetDatabase.SaveAssetIfDirty(_manager);
		}

		[TearDown]
		public void TearDown()
		{
			Call("RestoreLoader");
			AssetDatabase.DeleteAsset(Path);
		}

		[Test]
		public void TheLoaderIsBackAndSavedAfterABuild()
		{
			Assert.That(Call("StripLoader", _manager), Is.True);
			Assert.That(_manager.activeLoaders, Is.Empty);
			// something saves the project while it's out
			EditorUtility.SetDirty(_manager);
			AssetDatabase.SaveAssetIfDirty(_manager);
			Assert.That(SavedLoaders(), Is.Zero);

			Call("RestoreLoader");
			Assert.That(_manager.activeLoaders.Single(), Is.SameAs(_loader));
			Assert.That(EditorUtility.IsDirty(_manager), Is.False);
			Assert.That(SavedLoaders(), Is.EqualTo(1), "on disk too");
		}

		[Test]
		public void RestoringAgainChangesNothing()
		{
			Call("RestoreLoader");
			Assert.That(_manager.activeLoaders.Single(), Is.SameAs(_loader), "nothing was out");
			Call("StripLoader", _manager);
			// the postprocess step, the build script's end and the delayed call can all come
			Call("RestoreLoader");
			Call("RestoreLoader");
			Assert.That(_manager.activeLoaders.Single(), Is.SameAs(_loader));
		}

		[Test]
		public void TheNextBuildFindsTheLoaderAFailedOneLeftOut()
		{
			// the failed build never got to its postprocess step; the next one restores first
			Call("StripLoader", _manager);
			Call("RestoreLoader");
			Assert.That(Call("StripLoader", _manager), Is.True);
			Assert.That(_manager.activeLoaders, Is.Empty);
			Call("RestoreLoader");
			Assert.That(_manager.activeLoaders.Single(), Is.SameAs(_loader));
		}

		[Test]
		public void TheVrLevelIsInStandaloneBuilds()
		{
			var level = Array.IndexOf(QualitySettings.names, "VR");
			Assert.That(level, Is.GreaterThanOrEqualTo(0));
			Assert.That(QualitySettings.IsPlatformIncluded(nameof(BuildTargetGroup.Standalone), level), Is.True);
		}

		private static int SavedLoaders()
		{
			var lines = System.IO.File.ReadAllLines(Path);
			var start = Array.FindIndex(lines, line => line.TrimEnd().EndsWith("m_Loaders:") || line.Contains("m_Loaders: []"));
			Assert.That(start, Is.GreaterThanOrEqualTo(0));
			return lines.Skip(start + 1).TakeWhile(line => line.TrimStart().StartsWith("- ")).Count();
		}
	}
}
