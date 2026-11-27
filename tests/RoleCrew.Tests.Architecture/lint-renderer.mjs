import { readdir, readFile } from 'node:fs/promises';
import { isBuiltin } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { parse } from '@babel/parser';

const app = path.resolve(process.argv[2] ?? fileURLToPath(new URL('../../src/app/', import.meta.url)));
const hostDirs = new Set(['main', 'preload', 'scripts']);
const outputs = new Set(['dist', 'node_modules']);
const source = /\.[cm]?[jt]sx?$/i;

async function scan(directory) {
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    const file = path.join(directory, entry.name);
    if (entry.isDirectory()) {
      if (outputs.has(entry.name) || (directory === app && hostDirs.has(entry.name))) continue;
      await scan(file);
    } else if (source.test(entry.name)) {
      await checkFile(file);
    }
  }
}

function forbidden(specifier, file) {
  if (isBuiltin(specifier) || specifier.startsWith('node:') || /^electron(?:\/|$)/.test(specifier))
    return 'privileged module ' + JSON.stringify(specifier);
  if (/^(file:|\/|[A-Za-z]:[\\/])/.test(specifier))
    return 'absolute module path ' + JSON.stringify(specifier);
  if (specifier.startsWith('.')) {
    const target = path.relative(app, path.resolve(path.dirname(file), specifier)).split(path.sep)[0];
    if (target === '..' || hostDirs.has(target) || outputs.has(target))
      return 'module outside the renderer boundary ' + JSON.stringify(specifier);
  }
}

function moduleArgument(node) {
  switch (node.type) {
    case 'ImportDeclaration':
    case 'ExportNamedDeclaration':
    case 'ExportAllDeclaration': return node.source;
    case 'ImportExpression': return node.source;
    case 'TSExternalModuleReference': return node.expression;
    case 'TSImportType': return node.argument;
    case 'CallExpression':
    case 'OptionalCallExpression': {
      const callee = node.callee;
      if ((callee.type === 'Identifier' && callee.name === 'require') ||
          (callee.type === 'MemberExpression' && callee.object.name === 'module' &&
           (callee.property.name === 'require' || callee.property.value === 'require')))
        return node.arguments[0] ?? node;
    }
  }
}

function visit(node, file) {
  if (!node || typeof node !== 'object' || !node.type) return;
  const arg = moduleArgument(node);
  if (arg) {
    let specifier;
    if (arg.type === 'StringLiteral') specifier = arg.value;
    if (arg.type === 'TemplateLiteral' && !arg.expressions.length) specifier = arg.quasis[0].value.cooked;
    const problem = typeof specifier === 'string' ? forbidden(specifier, file) : 'non-literal module path';
    if (problem) {
      const { line, column } = arg.loc.start;
      console.error(path.relative(app, file) + ':' + line + ':' + (column + 1) + ' RCARCH005: ' + problem +
        '. Use the preload protocol client for privileged work.');
      process.exitCode = 1;
    }
  }
  for (const child of Object.values(node)) {
    if (Array.isArray(child)) child.forEach(value => visit(value, file));
    else visit(child, file);
  }
}

async function checkFile(file) {
  const code = await readFile(file, 'utf8');
  const plugins = [];
  if (/\.[cm]?tsx?$/i.test(file)) plugins.push('typescript');
  if (/\.[jt]sx$/i.test(file)) plugins.push('jsx');
  try {
    const ast = parse(code, { sourceType: 'unambiguous', createImportExpressions: true, plugins });
    visit(ast.program, file);
  } catch (error) {
    throw new Error(path.relative(app, file) + ': ' + error.message, { cause: error });
  }
}

await scan(app);
