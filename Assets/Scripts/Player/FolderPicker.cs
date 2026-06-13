// Visual Pinball Engine
// Copyright (C) 2026 freezy and VPE Team
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#elif UNITY_STANDALONE_WIN
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace VisualPinball.Engine.Player
{
	/// <summary>
	/// Native "choose a folder" dialog. The editor uses Unity's folder panel; a Windows standalone
	/// build uses the Win32 shell folder browser. On other standalone targets there is no native
	/// dialog (<see cref="IsSupported"/> is false), and callers fall back to a paste-a-path field.
	/// </summary>
	public static class FolderPicker
	{
		public static bool IsSupported
		{
			get {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
				return true;
#else
				return false;
#endif
			}
		}

		/// <summary>
		/// Opens a modal folder chooser. Returns false when the user cancels or no native dialog
		/// is available.
		/// </summary>
		public static bool TryPick(string title, string startPath, out string folder)
		{
			folder = null;
#if UNITY_EDITOR
			var chosen = EditorUtility.OpenFolderPanel(
				string.IsNullOrEmpty(title) ? "Choose folder" : title, startPath ?? string.Empty, string.Empty);
			if (string.IsNullOrWhiteSpace(chosen)) {
				return false;
			}
			// The editor panel returns forward slashes; normalize to the platform separator.
			folder = chosen.Replace('/', System.IO.Path.DirectorySeparatorChar);
			return true;
#elif UNITY_STANDALONE_WIN
			try {
				return TryPickWindows(title, out folder);
			} catch (Exception e) {
				Debug.LogWarning($"FolderPicker: native folder dialog failed ({e.Message}). Type the path instead.");
				return false;
			}
#else
			return false;
#endif
		}

#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
		private const int MaxPath = 260;
		private const uint BifReturnOnlyFsDirs = 0x0001;
		private const uint BifNewDialogStyle = 0x0040;
		private const uint BifEditBox = 0x0010;

		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
		private struct BrowseInfo
		{
			public IntPtr HwndOwner;
			public IntPtr PidlRoot;
			public IntPtr PszDisplayName;
			[MarshalAs(UnmanagedType.LPTStr)] public string LpszTitle;
			public uint UlFlags;
			public IntPtr Lpfn;
			public IntPtr LParam;
			public int IImage;
		}

		[DllImport("shell32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SHBrowseForFolder(ref BrowseInfo lpbi);

		[DllImport("shell32.dll", CharSet = CharSet.Auto)]
		private static extern bool SHGetPathFromIDList(IntPtr pidl, StringBuilder pszPath);

		[DllImport("ole32.dll")]
		private static extern void CoTaskMemFree(IntPtr pv);

		private static bool TryPickWindows(string title, out string folder)
		{
			folder = null;
			var displayBuffer = Marshal.AllocHGlobal(MaxPath * 2);
			try {
				var info = new BrowseInfo {
					HwndOwner = IntPtr.Zero,
					PidlRoot = IntPtr.Zero,
					PszDisplayName = displayBuffer,
					LpszTitle = string.IsNullOrEmpty(title) ? "Choose folder" : title,
					UlFlags = BifReturnOnlyFsDirs | BifNewDialogStyle | BifEditBox,
					Lpfn = IntPtr.Zero,
					LParam = IntPtr.Zero,
					IImage = 0,
				};

				var pidl = SHBrowseForFolder(ref info);
				if (pidl == IntPtr.Zero) {
					return false; // cancelled
				}
				try {
					var path = new StringBuilder(MaxPath);
					if (SHGetPathFromIDList(pidl, path)) {
						folder = path.ToString();
						return !string.IsNullOrWhiteSpace(folder);
					}
					return false;
				} finally {
					CoTaskMemFree(pidl);
				}
			} finally {
				Marshal.FreeHGlobal(displayBuffer);
			}
		}
#endif
	}
}
