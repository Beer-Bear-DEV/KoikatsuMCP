# KoikatsuMCP

[English](README.md) | [한국어](README.ko.md) | **日本語** | [简体中文](README.zh-CN.md)

コイカツ！本編（**KK / Unity 5.6.2f1 / Mono .NET 3.5 / BepInEx 5**）のキャラメイク（CharaMaker）を、AIエージェントからリアルタイムに制御できる **Streamable HTTP MCP（`2025-03-26`）プラグイン + Blender / `.zipmod` パイプライン**です。

> **対応タイトル**: コイカツ！本編（KK、`Koikatu.exe` / BepInEx 5）専用です。（コイカツ！サンシャイン等の他タイトルは現在公式サポート対象外です。）

---

## クイックスタート (Quick Start)

1. **Release ZIP をダウンロード**: [Releases ページ](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest)からゲーム導入用の **`KoikatsuMCP-v2.0.0.zip`** をダウンロードします。（このZIPには最上位に `BepInEx/` フォルダのみが含まれており、ゲームルートに不要なファイルを残しません。）
2. **ゲームルートへ展開**: `Koikatu.exe` があるコイカツ！のインストールフォルダに **`KoikatsuMCP-v2.0.0.zip` のみ**をそのまま展開します。展開後は以下の構成になります。
   ```text
   <KoikatsuDir>/
   └── BepInEx/
       └── plugins/
           └── KoikatsuMCP/
               ├── KoikatsuMCP.dll
               ├── KoikatsuMCP.Contracts.dll
               ├── KoikatsuMCP.Core.dll
               └── blender_tools/
                   ├── import_kk_reference.py
                   ├── export_kk_part.py
                   ├── zipmod_builder.py
                   └── requirements.txt
   ```
3. **ゲーム起動・動作確認**: コイカツ！を起動後、ブラウザで [`http://127.0.0.1:8765/health`](http://127.0.0.1:8765/health) にアクセスし、`"ok": true` を含む JSON が返れば導入完了です。
4. **MCP クライアント接続**: 下記の [MCP クライアント接続設定](#mcp-クライアント接続設定) をコピー＆ペーストしてすぐに利用できます。

---

## 機能別の前提要件 (3-Tier Requirements)

| ティア | 利用可能な機能 | 必須要件 |
| --- | --- | --- |
| **Tier 1: 基本 MCP（40+ ツール）** | 顔（52）・体（44）スライダー、統合スナップショット/復元、ボーン基準4方向ターンアラウンド撮影、アクセサリー精密配置、メッシュ頂点デルタ、任意MOD連携 | **コイカツ！（KK）+ BepInEx 5**（追加ランタイム不要） |
| **Tier 2: Blender カスタムパーツ リアルタイムプレビュー** | 頭部/ボディのリファレンス出力（`export_rig_reference`）、Blender モデリング・出力、ゲーム再起動なしのリアルタイムプレビュー（`preview_custom_mesh`） | **Blender 2.80+ / 4.x / 5.x**（Blender内蔵Pythonのみ使用、**外部 `pip` 不要**） |
| **Tier 3: `.zipmod` 自動パッケージング（任意）** | `build_zipmod` ツールによる Sideloader `.zipmod` の自動生成・検証・`mods/` 配備 | **Python 3.9+** + 依存パッケージ:<br>`pip install -r "<blenderToolsDir>/requirements.txt"` |

### 任意連携プラグイン (SoftDependency)

以下のプラグインはすべて任意です。未導入環境でもクラッシュせず、他のツールは正常に動作します。

| プラグイン | GUID | 連携機能 |
| --- | --- | --- |
| **KKAPI** | `marco.kkapi` | キャラメイク状態・キャラ検出の補強、MoreAccessories 拡張スロット対応 |
| **KK_MaterialEditor** (v5+) | `com.deathweasel.bepinex.materialeditor` | マテリアルのカラー・Float・Vector・キーワード・シェーダー・テクスチャのリアルタイム編集・リセット |
| **KKABMX** | `KKABMX.Core` | 顔・体・四肢ボーンの Scale / Position / Rotation / Length スライダー一括制御 |
| **KK_HairAccessoryCustomizer** | `com.deathweasel.bepinex.hairaccessorycustomizer` | 髪アクセサリーの色・光沢の自動同期 |

---

## MCP クライアント接続設定

KoikatsuMCP は **Streamable HTTP（`POST http://127.0.0.1:8765/mcp`、JSON-RPC 2.0、MCP `2025-03-26`）** エンドポイントを提供します。（ポートを変更した場合は `BepInEx/config/com.koikatsu.mcp.cfg` の `[Server] Port` に合わせてください。）

### 1. Streamable HTTP ネイティブ対応クライアント (Antigravity / Cursor / Claude Code / VS Code)

**Antigravity (`mcp_config.json`) / Cursor (`~/.cursor/mcp.json`)**:

```json
{
  "mcpServers": {
    "koikatsu": {
      "url": "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)"
    }
  }
}
```

**Claude Code (`.mcp.json`) / VS Code（`.vscode/mcp.json` では最上位キーに `"servers"` を使用）**:

```json
{
  "mcpServers": {
    "koikatsu": {
      "type": "http",
      "url": "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)"
    }
  }
}
```

### 2. Claude Desktop（ローカル `stdio` クライアント向け `mcp-remote` ブリッジ）

Claude Desktop の `claude_desktop_config.json` はローカル `stdio` 方式のみ直接対応しているため、Node.js 環境の `mcp-remote` ブリッジ経由で接続します。

```json
{
  "mcpServers": {
    "koikatsu": {
      "command": "npx",
      "args": ["-y", "mcp-remote", "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)", "--allow-http"]
    }
  }
}
```

> **注意**: `mcp-remote` の利用には Node.js（LTS）が必要です。KoikatsuMCP はリクエスト／レスポンス型の `POST /mcp` のみ提供し、`GET /mcp` の SSE ストリームには `405 Method Not Allowed` を返すため、ブリッジのバージョンによっては Streamable HTTP（`http-only`）モード指定が必要になる場合があります。

---

## 提供 MCP ツール一覧（全46種）

| カテゴリ | ツール | 説明 |
| --- | --- | --- |
| 状態・カメラ・ターンアラウンド | `ping`, `get_status`, `enter_maker`, `get_camera`, `set_camera`, `capture_screenshot`, `capture_turnaround`, `reload_core` | シーン・キャラ・ローカルパス（`blenderToolsDir`, `detectedBlenderExe`, `modsDir`）取得、ボーン（`cf_j_head`/`cf_j_spine03`/`cf_j_hips`）基準 `face_*`/`bust_*`/`full_*` プリセット、UI非表示4方向撮影 + 2x2シート生成 |
| 顔・体・スナップショット | `get_face_params`, `get_body_params`, `set_face_params`, `set_body_params`, `save_snapshot`, `list_snapshots`, `restore_snapshot`, `delete_snapshot` | 顔（52）・体（44）スライダーのリアルタイム編集/UI同期、ABMX・アクセ・メッシュデルタを含む統合スナップショット保存/復元 |
| Material Editor | `list_materials`, `list_shaders`, `get_material_properties`, `set_material_color`, `set_material_float`, `set_material_vector`, `set_material_keyword`, `set_material_shader`, `set_material_texture`, `reset_material_property` | `KK_MaterialEditor` v5 連携によるマテリアル取得・編集・リセット |
| アクセサリー・髪アクセ | `list_accessories`, `set_accessory_id`, `set_accessory_transform`, `set_accessory_color`, `set_hair_accessory_customizer` | スロット装着/解除、0.1mm / 0.1° 精密移動（`addMove[0]`/`[1]`）、カラー1〜4、`KK_HairAccessoryCustomizer` 切替 |
| KKABMX ボーン制御 | `list_abmx_bones`, `get_abmx`, `set_abmx` | 顔・体・四肢ボーンの `ScaleModifier`/`PositionModifier`/`RotationModifier`/`LengthModifier` 取得・一括編集 |
| メッシュ頂点デルタ | `list_character_meshes`, `export_mesh_base`, `apply_mesh_vertex_deltas`, `save_mesh_delta_preset`, `load_mesh_delta_preset`, `reset_mesh_vertex_deltas`, `set_body_preview_mode` | `cf_O_face`/`o_body_a` のトポロジー検証付きリアルタイムスカルプト・プレビュー、首シーム（`lock_seam_vertices`）自動保護、衣装非表示切替 |
| Blender プレビュー・`.zipmod` | `export_rig_reference`, `preview_custom_mesh`, `update_custom_preview`, `clear_custom_preview`, `build_zipmod` | 頭部/ボディのガイド＆アタッチポイント出力、再起動なしのカスタム髪/アクセ装着プレビュー（既存髪非表示）、Unity 5.6.2f1 `.zipmod` 自動ビルド・検証・配備 |

---

## 主な設定とセキュリティ (`BepInEx/config/com.koikatsu.mcp.cfg`)

初回起動時に `BepInEx/config/com.koikatsu.mcp.cfg` が自動生成されます。

| セクション | キー | デフォルト | 説明 |
| --- | --- | --- | --- |
| `[Server]` | `BindAddress` | `127.0.0.1` | ローカルセキュリティのため、必ずループバック（`127.0.0.1`）維持を推奨します。 |
| `[Server]` | `Port` | `8765` | HTTP MCP サーバーのポート番号。他アプリと競合する場合は変更後にゲームを再起動してください。 |
| `[Server]` | `AutoStart` | `true` | ゲーム起動時にサーバーを自動起動するかどうか。 |
| `[Security]` | `AllowedOrigins` | `""` | 追加許可するブラウザ `Origin`（カンマ／セミコロン区切り、`*` 不可）。既定ではループバック（`http://127.0.0.1`, `http://localhost`）のみ許可し、外部 `Origin`/`Host` は `403 Forbidden` で遮断します。 |
| `[Security]` | `AllowNonLoopbackBind` | `false` | `false` の場合、非ループバックの `BindAddress` 指定を `127.0.0.1` へ強制フォールバックします。無認証 LAN 公開を防ぐため `false` を維持してください。 |
| `[Security]` | `AdditionalAllowedRoots` | `""` | ファイル読み取り許可ルートを追加する場合にセミコロン（`;`）区切りで指定します。書き込みは `UserData/mcp/` 配下に厳格隔離されます。 |
| `[Security]` | `AllowExternalReadPaths` | `false` | `UserData/mcp/` および `AdditionalAllowedRoots` 外からのファイル読み取り許可設定。 |
| `[Runtime]` | `RunInBackground` | `true` | ゲームウィンドウが非アクティブ／最小化状態でも MCP リクエストを処理します。 |
| `[Runtime]` | `EnableHotReload` | `false` | **開発者専用 Opt-in**。通常利用では `false` 推奨（`POST /admin/reload`・`reload_core`・ショートカットをすべて無効化）。 |
| `[Runtime]` | `HotReloadHotkey` | `None` | ランタイムホットリロード用ショートカットキー（`EnableHotReload = true` 時のみ有効）。 |
| `[Blender]` | `BlenderExePath` | `""` | Blender 実行ファイルの明示パス（空欄時は `PATH`・`Program Files`・レジストリから自動検出）。 |
| `[Blender]` | `PythonExePath` | `""` | `.zipmod` ビルド用 Python 3 パス（空欄時は自動検出、Microsoft Store の `WindowsApps` スタブは自動除外）。 |
| `[Logging]` | `EnableFileLog` | `false` | `UserData/mcp/logs/` への日別ファイルログ追加出力を有効化（既定では `BepInEx/LogOutput.log` のみ使用）。 |
| `[Logging]` | `LogLevel` | `Info` | 最小ログレベル（`Info`, `Warning`, `Error`）。 |

---

## AI スキル導入ガイド（一般ユーザー向け4種・任意）

[Releases ページ](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest)の別ファイル **`KoikatsuMCP-skills-v2.0.0.zip`**（または本リポジトリの `skills/` フォルダ）には、AIエージェントが KoikatsuMCP のワークフローを正確に実行するための**一般ユーザー向けスキル4種**が同梱されています。

- `kk-sculpt-loop/SKILL.md` — 顔（52）・体（44）・KKABMX の反復造形と2x2ターンアラウンド検収
- `kk-lookdev-acc/SKILL.md` — アクセサリーの0.1mm/0.1°配置、`HairAccessoryCustomizer`、`MaterialEditor` v5 ルックデブ
- `kk-mesh-delta/SKILL.md` — `cf_O_face`/`o_body_a` の首シーム保護付きリアルタイム頂点デルタ・スカルプト
- `kk-blender-part/SKILL.md` — Blender リファレンス読み込み → カスタム髪/アクセ制作 → リアルタイムプレビュー → `.zipmod` ビルド

`KoikatsuMCP-skills-v2.0.0.zip` を利用中の AI エージェントのスキルディレクトリ（例：Antigravity `~/.gemini/config/skills/` またはワークスペース `.agents/skills/`）へ展開して登録してください。（ゲームフォルダへ入れる必要はありません。リポジトリ内の `dev-skills/kk-mcp-dev/` は C# プラグイン開発者専用のため一般ユーザーは不要です。）

---

## トラブルシューティング

- **`http://127.0.0.1:8765/health` に接続できない**: `BepInEx/LogOutput.log` の `KoikatsuMCP` ログを確認してください。8765番ポートが競合している場合は `BepInEx/config/com.koikatsu.mcp.cfg` の `[Server] Port` を変更してゲームを再起動します。
- **パス拒否エラー（`outside allowed roots`）が出る**: `PathGuard` セキュリティサンドボックスが作動しています。作業ファイルを `<KoikatsuDir>/UserData/mcp/` 配下（例：`UserData/mcp/work/`）に配置するか、`com.koikatsu.mcp.cfg` の `[Security] AdditionalAllowedRoots` にフォルダを追加してください。
- **`build_zipmod` で Python または `UnityPy`/`Pillow` エラーが出る**: 公式 Python 3.9+ をインストールし、`get_status` が返す `blenderTools.requirementsTxt` のパスに対して `pip install -r "<path>/requirements.txt"` を実行してください。Windows の Microsoft Store 偽スタブ（`WindowsApps\python.exe`）は自動で無視されます。

---

## 開発者向けビルド・リリースパッケージング (Contributors)

### 1. ローカルビルド環境の構築

1. .NET SDK（MSBuild）をインストールします。（`Directory.Build.props` により、コイカツ！の `Managed` DLL のみを参照する純粋な `net35` + `NoStdLib` ビルドが強制されます。）
2. `Directory.Build.props.user.example` を `Directory.Build.props.user`（gitignored）にコピーし、`<KoikatsuDir>` にご自身のコイカツ！インストール先を設定します。（または環境変数 `KOIKATSU_DIR` を設定）

### 2. ビルド・開発・パッケージング用コマンド

```powershell
# 1. フルビルドおよび <KoikatsuDir>\BepInEx\plugins\KoikatsuMCP\ への配備
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 2. Core 無停止ホットリロード（com.koikatsu.mcp.cfg で EnableHotReload = true が必要）
powershell -ExecutionPolicy Bypass -File scripts\hot_reload.ps1

# 3. コールド再起動 + 16種 E2E スモークテスト + LogOutput.log 監査
powershell -ExecutionPolicy Bypass -File scripts\dev_test.ps1

# 4. 一般ユーザー向け Release ZIP 2種の生成・自動検証
#    - dist/KoikatsuMCP-v2.0.0.zip        (ゲームルート導入用、BepInEx/ のみ)
#    - dist/KoikatsuMCP-skills-v2.0.0.zip (AI クライアント登録用スキル4種)
powershell -ExecutionPolicy Bypass -File scripts\pack_release.ps1
```

---

## ライセンス

本プロジェクトは [MIT License](LICENSE) の下で公開されています。（別途導入するコイカツ！ゲーム本編およびサードパーティ製 BepInEx MOD の著作権は各権利者に帰属します。）