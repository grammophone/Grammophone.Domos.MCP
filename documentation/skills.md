# Skills

Tools tell a model what it can do. A skill tells it how to do a whole task well: the order of the calls, what to check, what to ask the user, and what to report. A skill is a folder with a `SKILL.md` file, in the [Agent Skills](https://agentskills.io) format, whose YAML frontmatter carries a `name` and a `description`.

Hosts usually install skills from the user's disk. Through the MCP Skills extension (SEP-2640), the server itself offers its skills. A host supporting the extension lists them when it connects, shows the model only each name and description, and loads the full text when the task calls for it. The user connects to the server once and gets the tools and the skills together.

## Serving A Skill

`WithDomosSkillFromResources` serves a skill from text files embedded in an assembly:

```csharp
services.AddDomosMcpServer(options => { ... })
	.WithDomosTools<AlbumTools>()
	.WithDomosSkillFromResources(typeof(AlbumTools).Assembly, "skills/release-planning");
```

Embed the files with logical names that keep their directories, because default manifest resource names flatten them into dots:

```xml
<ItemGroup>
	<EmbeddedResource Include="Skills\release-planning\SKILL.md" LogicalName="skills/release-planning/SKILL.md" />
	<EmbeddedResource Include="Skills\release-planning\references\genres.md" LogicalName="skills/release-planning/references/genres.md" />
</ItemGroup>
```

The skill may live outside the project, for example next to its documentation. Include it from there with `Link` metadata, so that there is a single copy.

## Rules

- Exactly one file must be `SKILL.md`. Its frontmatter `name` must equal the last segment of the resource directory, here `release-planning`. Other files are referenced from `SKILL.md` by relative paths.
- The files are read once, as UTF-8 text. A byte order mark is dropped, because the frontmatter must start the file.
- The SDK computes the SHA-256 digest and size of every file, which hosts verify. It refuses to start the server when the files do not form a valid skill, for example when the frontmatter is malformed.
- The skill and its files are served behind the same authorization as the tools.
- Only text files are supported by this helper. For other files, use the SDK's `WithSkillPackages` directly.

## Writing The Skill

- Keep the policy of the task in the skill and out of the tool descriptions. Tools describe only what they do, so that users and other skills can combine them freely.
- Write the description for the model's decision to load the skill: what it does, and when to use it, in the user's words.
- Hosts may ignore frontmatter fields beyond `name` and `description`, such as allowed tools or hooks. Do not rely on them.
- Hosts may limit the size of a skill. Keep files small and split references into separate files.

## Status

The Skills extension of the MCP C# SDK is experimental, under the diagnostic `MCPEXP005`, which the helper suppresses internally. Hosts without the extension ignore the skills, so the tools keep working everywhere.
