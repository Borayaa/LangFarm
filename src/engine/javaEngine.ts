import { CropId, Direction, DroneAction, GameState, ResourceId, ScriptExecutionResult, SqlQueryResult } from '../types/game';
import { applyDroneAction, cloneGameState, getCropCurrentYield, getTileAt } from './farmSimulation';
import { FarmDatabase } from './sqliteEngine';

/**
 * Full Java OOP Interpreter for JavaFarmer:
 * Supports interfaces, implements contract verification, classes, extends inheritance,
 * constructors, super(...), this, fields, public/private/protected/static modifiers,
 * new Object instantiation, polymorphism, type casts, loops, conditionals, arrays,
 * System.out.println, and live Farm.* API.
 */

interface Token {
  type: 'IDENT' | 'NUMBER' | 'STRING' | 'OP' | 'PUNC' | 'EOF';
  value: string;
  line: number;
}

const TWO_CHAR_OPS = new Set(['==', '!=', '<=', '>=', '&&', '||', '++', '--', '+=', '-=', '*=', '/=']);
const SINGLE_OPS = new Set(['+', '-', '*', '/', '%', '=', '<', '>', '!', '&', '|']);
const PUNCS = new Set(['(', ')', '{', '}', '[', ']', ';', ',', '.', ':']);

function tokenize(source: string): Token[] {
  const tokens: Token[] = [];
  let i = 0;
  let line = 1;

  while (i < source.length) {
    const ch = source[i];
    if (ch === '\n') {
      line++;
      i++;
      continue;
    }
    if (/\s/.test(ch)) {
      i++;
      continue;
    }
    // Line comment
    if (ch === '/' && source[i + 1] === '/') {
      while (i < source.length && source[i] !== '\n') i++;
      continue;
    }
    // Block comment
    if (ch === '/' && source[i + 1] === '*') {
      i += 2;
      while (i < source.length && !(source[i] === '*' && source[i + 1] === '/')) {
        if (source[i] === '\n') line++;
        i++;
      }
      i += 2;
      continue;
    }
    // String literal
    if (ch === '"') {
      let str = '';
      i++;
      while (i < source.length && source[i] !== '"') {
        if (source[i] === '\\' && i + 1 < source.length) {
          const esc = source[i + 1];
          str += esc === 'n' ? '\n' : esc === 't' ? '\t' : esc;
          i += 2;
        } else {
          str += source[i++];
        }
      }
      i++; // closing "
      tokens.push({ type: 'STRING', value: str, line });
      continue;
    }
    // Number
    if (/[0-9]/.test(ch)) {
      let num = '';
      while (i < source.length && /[0-9.]/.test(source[i])) {
        num += source[i++];
      }
      tokens.push({ type: 'NUMBER', value: num, line });
      continue;
    }
    // Identifier / keyword
    if (/[a-zA-Z_$]/.test(ch)) {
      let ident = '';
      while (i < source.length && /[a-zA-Z0-9_$]/.test(source[i])) {
        ident += source[i++];
      }
      tokens.push({ type: 'IDENT', value: ident, line });
      continue;
    }
    // Two-char op
    const two = source.slice(i, i + 2);
    if (TWO_CHAR_OPS.has(two)) {
      tokens.push({ type: 'OP', value: two, line });
      i += 2;
      continue;
    }
    if (SINGLE_OPS.has(ch)) {
      tokens.push({ type: 'OP', value: ch, line });
      i++;
      continue;
    }
    if (PUNCS.has(ch)) {
      tokens.push({ type: 'PUNC', value: ch, line });
      i++;
      continue;
    }
    throw new Error(`Unexpected character '${ch}' at line ${line}`);
  }

  tokens.push({ type: 'EOF', value: '', line });
  return tokens;
}

// ================= AST NODES =================

interface Param {
  type: string;
  name: string;
}

interface InterfaceMethodSig {
  name: string;
  returnType: string;
  params: Param[];
}

interface InterfaceDecl {
  kind: 'interface';
  name: string;
  methods: InterfaceMethodSig[];
}

interface FieldDecl {
  name: string;
  type: string;
  isStatic: boolean;
  init?: Expr;
}

interface ConstructorDecl {
  params: Param[];
  body: Stmt[];
}

interface MethodDecl {
  name: string;
  returnType: string;
  isStatic: boolean;
  params: Param[];
  body: Stmt[];
}

interface ClassDecl {
  kind: 'class';
  name: string;
  superClass: string | null;
  interfaces: string[];
  fields: FieldDecl[];
  constructors: ConstructorDecl[];
  methods: MethodDecl[];
}

type Stmt =
  | { kind: 'block'; stmts: Stmt[] }
  | { kind: 'var'; varType: string; name: string; init?: Expr }
  | { kind: 'expr'; expr: Expr }
  | { kind: 'if'; cond: Expr; thenBranch: Stmt; elseBranch?: Stmt }
  | { kind: 'while'; cond: Expr; body: Stmt }
  | { kind: 'for'; init?: Stmt; cond?: Expr; update?: Expr; body: Stmt }
  | { kind: 'return'; value?: Expr }
  | { kind: 'superCall'; args: Expr[] }
  | { kind: 'break' }
  | { kind: 'continue' };

type Expr =
  | { kind: 'literal'; value: number | string | boolean | null }
  | { kind: 'ident'; name: string }
  | { kind: 'this' }
  | { kind: 'new'; className: string; args: Expr[] }
  | { kind: 'newArray'; elemType: string; size?: Expr; elements?: Expr[] }
  | { kind: 'arrayLit'; elements: Expr[] }
  | { kind: 'member'; object: Expr; prop: string }
  | { kind: 'index'; object: Expr; index: Expr }
  | { kind: 'call'; callee: Expr; args: Expr[] }
  | { kind: 'unary'; op: string; expr: Expr }
  | { kind: 'postfix'; op: string; target: Expr }
  | { kind: 'binary'; op: string; left: Expr; right: Expr }
  | { kind: 'assign'; op: string; target: Expr; value: Expr }
  | { kind: 'cast'; targetType: string; expr: Expr }
  | { kind: 'instanceof'; expr: Expr; typeName: string };

const MODIFIERS = new Set(['public', 'private', 'protected', 'static', 'final', 'abstract', 'override']);
const PRIMITIVE_TYPES = new Set(['int', 'double', 'float', 'long', 'boolean', 'String', 'void', 'var', 'char', 'Object']);

class Parser {
  private tokens: Token[];
  private pos = 0;

  constructor(tokens: Token[]) {
    this.tokens = tokens;
  }

  private peek(offset = 0): Token {
    return this.tokens[Math.min(this.pos + offset, this.tokens.length - 1)];
  }

  private next(): Token {
    return this.tokens[this.pos++];
  }

  private match(value: string): boolean {
    if (this.peek().value === value) {
      this.pos++;
      return true;
    }
    return false;
  }

  private expect(value: string): Token {
    const tok = this.peek();
    if (tok.value !== value) {
      throw new Error(`Java syntax error at line ${tok.line}: expected '${value}', got '${tok.value || 'EOF'}'`);
    }
    return this.next();
  }

  private skipAnnotations(): void {
    while (this.peek().value === '@') {
      this.next();
      this.next();
    }
  }

  private parseType(): string {
    const base = this.next().value;
    let type = base;
    // Generic params e.g. ArrayList<String>
    if (this.peek().value === '<') {
      let depth = 0;
      do {
        const t = this.next().value;
        type += t;
        if (t === '<') depth++;
        if (t === '>') depth--;
      } while (depth > 0 && this.peek().type !== 'EOF');
    }
    while (this.peek().value === '[' && this.peek(1).value === ']') {
      this.next();
      this.next();
      type += '[]';
    }
    return type;
  }

  public parseProgram(): { interfaces: InterfaceDecl[]; classes: ClassDecl[]; topStmts: Stmt[] } {
    const interfaces: InterfaceDecl[] = [];
    const classes: ClassDecl[] = [];
    const topStmts: Stmt[] = [];

    while (this.peek().type !== 'EOF') {
      if (this.peek().value === 'import' || this.peek().value === 'package') {
        while (this.peek().type !== 'EOF' && this.peek().value !== ';') this.next();
        this.match(';');
        continue;
      }

      // Lookahead past modifiers to see if interface or class
      let look = 0;
      while (MODIFIERS.has(this.peek(look).value)) look++;
      const kw = this.peek(look).value;

      if (kw === 'interface') {
        while (MODIFIERS.has(this.peek().value)) this.next();
        interfaces.push(this.parseInterface());
      } else if (kw === 'class') {
        while (MODIFIERS.has(this.peek().value)) this.next();
        classes.push(this.parseClass());
      } else {
        topStmts.push(this.parseStatement());
      }
    }

    return { interfaces, classes, topStmts };
  }

  private parseInterface(): InterfaceDecl {
    this.expect('interface');
    const name = this.next().value;
    this.expect('{');
    const methods: InterfaceMethodSig[] = [];
    while (this.peek().value !== '}' && this.peek().type !== 'EOF') {
      while (MODIFIERS.has(this.peek().value) || this.peek().value === 'default') this.next();
      const returnType = this.parseType();
      const methodName = this.next().value;
      const params = this.parseParamList();
      this.expect(';');
      methods.push({ name: methodName, returnType, params });
    }
    this.expect('}');
    return { kind: 'interface', name, methods };
  }

  private parseClass(): ClassDecl {
    this.expect('class');
    const name = this.next().value;
    let superClass: string | null = null;
    const interfaces: string[] = [];

    if (this.match('extends')) {
      superClass = this.next().value;
    }
    if (this.match('implements')) {
      do {
        interfaces.push(this.next().value);
      } while (this.match(','));
    }

    this.expect('{');
    const fields: FieldDecl[] = [];
    const constructors: ConstructorDecl[] = [];
    const methods: MethodDecl[] = [];

    while (this.peek().value !== '}' && this.peek().type !== 'EOF') {
      this.skipAnnotations();
      let isStatic = false;
      while (MODIFIERS.has(this.peek().value)) {
        if (this.next().value === 'static') isStatic = true;
      }

      // Constructor: ClassName(...)
      if (this.peek().value === name && this.peek(1).value === '(') {
        this.next();
        const params = this.parseParamList();
        const body = this.parseBlockStatements();
        constructors.push({ params, body });
        continue;
      }

      const memberType = this.parseType();
      const memberName = this.next().value;

      if (this.peek().value === '(') {
        const params = this.parseParamList();
        const body = this.parseBlockStatements();
        methods.push({ name: memberName, returnType: memberType, isStatic, params, body });
      } else {
        let init: Expr | undefined;
        if (this.match('=')) {
          init = this.parseExpression();
        }
        this.expect(';');
        fields.push({ name: memberName, type: memberType, isStatic, init });
      }
    }

    this.expect('}');
    return { kind: 'class', name, superClass, interfaces, fields, constructors, methods };
  }

  private parseParamList(): Param[] {
    this.expect('(');
    const params: Param[] = [];
    if (this.peek().value !== ')') {
      do {
        if (this.peek().value === 'final') this.next();
        const type = this.parseType();
        const name = this.next().value;
        params.push({ type, name });
      } while (this.match(','));
    }
    this.expect(')');
    return params;
  }

  private parseBlockStatements(): Stmt[] {
    this.expect('{');
    const stmts: Stmt[] = [];
    while (this.peek().value !== '}' && this.peek().type !== 'EOF') {
      stmts.push(this.parseStatement());
    }
    this.expect('}');
    return stmts;
  }

  private isVarDeclStart(): boolean {
    const t0 = this.peek(0);
    const t1 = this.peek(1);
    if (t0.type !== 'IDENT') return false;
    if (t0.value === 'final') return true;
    if (PRIMITIVE_TYPES.has(t0.value) && t1.type === 'IDENT') return true;
    if (PRIMITIVE_TYPES.has(t0.value) && t1.value === '[' && this.peek(2).value === ']') return true;
    // Class/Interface type declaration: TypeName varName or TypeName[] varName or TypeName<T> varName
    if (/^[A-Z]/.test(t0.value)) {
      if (t1.type === 'IDENT') return true;
      if (t1.value === '[' && this.peek(2).value === ']' && this.peek(3).type === 'IDENT') return true;
      if (t1.value === '<') {
        let idx = 2;
        let depth = 1;
        while (depth > 0 && this.peek(idx).type !== 'EOF') {
          if (this.peek(idx).value === '<') depth++;
          if (this.peek(idx).value === '>') depth--;
          idx++;
        }
        if (this.peek(idx).type === 'IDENT') return true;
      }
    }
    return false;
  }

  private parseStatement(): Stmt {
    const tok = this.peek();
    if (tok.value === '{') {
      return { kind: 'block', stmts: this.parseBlockStatements() };
    }
    if (tok.value === 'if') {
      this.next();
      this.expect('(');
      const cond = this.parseExpression();
      this.expect(')');
      const thenBranch = this.parseStatement();
      let elseBranch: Stmt | undefined;
      if (this.match('else')) {
        elseBranch = this.parseStatement();
      }
      return { kind: 'if', cond, thenBranch, elseBranch };
    }
    if (tok.value === 'while') {
      this.next();
      this.expect('(');
      const cond = this.parseExpression();
      this.expect(')');
      const body = this.parseStatement();
      return { kind: 'while', cond, body };
    }
    if (tok.value === 'for') {
      this.next();
      this.expect('(');
      let init: Stmt | undefined;
      if (this.peek().value !== ';') {
        if (this.isVarDeclStart()) {
          init = this.parseVarDecl(false);
        } else {
          init = { kind: 'expr', expr: this.parseExpression() };
        }
      }
      this.expect(';');
      let cond: Expr | undefined;
      if (this.peek().value !== ';') cond = this.parseExpression();
      this.expect(';');
      let update: Expr | undefined;
      if (this.peek().value !== ')') update = this.parseExpression();
      this.expect(')');
      const body = this.parseStatement();
      return { kind: 'for', init, cond, update, body };
    }
    if (tok.value === 'return') {
      this.next();
      let value: Expr | undefined;
      if (this.peek().value !== ';') value = this.parseExpression();
      this.expect(';');
      return { kind: 'return', value };
    }
    if (tok.value === 'break') {
      this.next();
      this.expect(';');
      return { kind: 'break' };
    }
    if (tok.value === 'continue') {
      this.next();
      this.expect(';');
      return { kind: 'continue' };
    }
    if (tok.value === 'super' && this.peek(1).value === '(') {
      this.next();
      const args = this.parseArgList();
      this.expect(';');
      return { kind: 'superCall', args };
    }
    if (this.isVarDeclStart()) {
      return this.parseVarDecl(true);
    }

    const expr = this.parseExpression();
    this.expect(';');
    return { kind: 'expr', expr };
  }

  private parseVarDecl(expectSemi: boolean): Stmt {
    if (this.peek().value === 'final') this.next();
    const varType = this.parseType();
    const name = this.next().value;
    let init: Expr | undefined;
    if (this.match('=')) {
      if (this.peek().value === '{') {
        init = this.parseArrayLit();
      } else {
        init = this.parseExpression();
      }
    }
    if (expectSemi) this.expect(';');
    return { kind: 'var', varType, name, init };
  }

  private parseArrayLit(): Expr {
    this.expect('{');
    const elements: Expr[] = [];
    if (this.peek().value !== '}') {
      do {
        elements.push(this.parseExpression());
      } while (this.match(','));
    }
    this.expect('}');
    return { kind: 'arrayLit', elements };
  }

  private parseArgList(): Expr[] {
    this.expect('(');
    const args: Expr[] = [];
    if (this.peek().value !== ')') {
      do {
        args.push(this.parseExpression());
      } while (this.match(','));
    }
    this.expect(')');
    return args;
  }

  private parseExpression(): Expr {
    return this.parseAssignment();
  }

  private parseAssignment(): Expr {
    const left = this.parseOr();
    const op = this.peek().value;
    if (op === '=' || op === '+=' || op === '-=' || op === '*=' || op === '/=') {
      this.next();
      const right = this.parseAssignment();
      return { kind: 'assign', op, target: left, value: right };
    }
    return left;
  }

  private parseOr(): Expr {
    let left = this.parseAnd();
    while (this.match('||')) {
      left = { kind: 'binary', op: '||', left, right: this.parseAnd() };
    }
    return left;
  }

  private parseAnd(): Expr {
    let left = this.parseEquality();
    while (this.match('&&')) {
      left = { kind: 'binary', op: '&&', left, right: this.parseEquality() };
    }
    return left;
  }

  private parseEquality(): Expr {
    let left = this.parseComparison();
    while (this.peek().value === '==' || this.peek().value === '!=') {
      const op = this.next().value;
      left = { kind: 'binary', op, left, right: this.parseComparison() };
    }
    return left;
  }

  private parseComparison(): Expr {
    let left = this.parseAdditive();
    while (
      this.peek().value === '<' ||
      this.peek().value === '>' ||
      this.peek().value === '<=' ||
      this.peek().value === '>=' ||
      this.peek().value === 'instanceof'
    ) {
      const op = this.next().value;
      if (op === 'instanceof') {
        const typeName = this.next().value;
        left = { kind: 'instanceof', expr: left, typeName };
      } else {
        left = { kind: 'binary', op, left, right: this.parseAdditive() };
      }
    }
    return left;
  }

  private parseAdditive(): Expr {
    let left = this.parseMultiplicative();
    while (this.peek().value === '+' || this.peek().value === '-') {
      const op = this.next().value;
      left = { kind: 'binary', op, left, right: this.parseMultiplicative() };
    }
    return left;
  }

  private parseMultiplicative(): Expr {
    let left = this.parseUnary();
    while (this.peek().value === '*' || this.peek().value === '/' || this.peek().value === '%') {
      const op = this.next().value;
      left = { kind: 'binary', op, left, right: this.parseUnary() };
    }
    return left;
  }

  private parseUnary(): Expr {
    // Check type cast: (ClassName) expr or (int) expr
    if (
      this.peek().value === '(' &&
      this.peek(1).type === 'IDENT' &&
      this.peek(2).value === ')' &&
      (PRIMITIVE_TYPES.has(this.peek(1).value) || /^[A-Z]/.test(this.peek(1).value)) &&
      this.peek(3).value !== ';' &&
      this.peek(3).value !== ')' &&
      this.peek(3).value !== ',' &&
      !TWO_CHAR_OPS.has(this.peek(3).value) &&
      !['+', '-', '*', '/', '%', '<', '>', '==', '!='].includes(this.peek(3).value)
    ) {
      this.next();
      const targetType = this.next().value;
      this.next();
      return { kind: 'cast', targetType, expr: this.parseUnary() };
    }

    if (this.peek().value === '!' || this.peek().value === '-') {
      const op = this.next().value;
      return { kind: 'unary', op, expr: this.parseUnary() };
    }
    return this.parsePostfix();
  }

  private parsePostfix(): Expr {
    let expr = this.parsePrimary();
    while (true) {
      if (this.match('.')) {
        const prop = this.next().value;
        expr = { kind: 'member', object: expr, prop };
      } else if (this.peek().value === '(') {
        const args = this.parseArgList();
        expr = { kind: 'call', callee: expr, args };
      } else if (this.match('[')) {
        const index = this.parseExpression();
        this.expect(']');
        expr = { kind: 'index', object: expr, index };
      } else if (this.peek().value === '++' || this.peek().value === '--') {
        const op = this.next().value;
        expr = { kind: 'postfix', op, target: expr };
      } else {
        break;
      }
    }
    return expr;
  }

  private parsePrimary(): Expr {
    const tok = this.peek();
    if (tok.type === 'NUMBER') {
      this.next();
      return { kind: 'literal', value: Number(tok.value) };
    }
    if (tok.type === 'STRING') {
      this.next();
      return { kind: 'literal', value: tok.value };
    }
    if (tok.value === 'true') {
      this.next();
      return { kind: 'literal', value: true };
    }
    if (tok.value === 'false') {
      this.next();
      return { kind: 'literal', value: false };
    }
    if (tok.value === 'null') {
      this.next();
      return { kind: 'literal', value: null };
    }
    if (tok.value === 'this') {
      this.next();
      return { kind: 'this' };
    }
    if (tok.value === 'new') {
      this.next();
      const typeName = this.next().value;
      // Optional generics <...>
      if (this.peek().value === '<') {
        let depth = 0;
        do {
          const v = this.next().value;
          if (v === '<') depth++;
          if (v === '>') depth--;
        } while (depth > 0 && this.peek().type !== 'EOF');
      }
      if (this.match('[')) {
        let size: Expr | undefined;
        if (this.peek().value !== ']') size = this.parseExpression();
        this.expect(']');
        let elements: Expr[] | undefined;
        if (this.peek().value === '{') {
          const lit = this.parseArrayLit();
          if (lit.kind === 'arrayLit') elements = lit.elements;
        }
        return { kind: 'newArray', elemType: typeName, size, elements };
      }
      const args = this.parseArgList();
      return { kind: 'new', className: typeName, args };
    }
    if (this.match('(')) {
      const expr = this.parseExpression();
      this.expect(')');
      return expr;
    }
    if (tok.type === 'IDENT') {
      this.next();
      return { kind: 'ident', name: tok.value };
    }
    throw new Error(`Unexpected token '${tok.value || 'EOF'}' at line ${tok.line}`);
  }
}

// ================= RUNTIME =================

interface JavaObject {
  __javaObject: true;
  className: string;
  fields: Record<string, unknown>;
}

class ReturnSignal {
  constructor(public value: unknown) {}
}
class BreakSignal {}
class ContinueSignal {}

type Env = Map<string, unknown>;

export function executeJavaScript(
  source: string,
  initialState: GameState,
  db: FarmDatabase | null = null
): ScriptExecutionResult {
  const logs: string[] = [];
  const actions: DroneAction[] = [];
  const sqlResults: SqlQueryResult[] = [];
  let simState = cloneGameState(initialState);
  let steps = 0;
  const MAX_STEPS = 4000;
  let objectsCreated = 0;

  try {
    const tokens = tokenize(source);
    const parser = new Parser(tokens);
    const program = parser.parseProgram();

    const interfaceMap = new Map<string, InterfaceDecl>();
    for (const iface of program.interfaces) {
      interfaceMap.set(iface.name, iface);
    }

    const classMap = new Map<string, ClassDecl>();
    for (const cls of program.classes) {
      classMap.set(cls.name, cls);
    }

    // Verify all `implements` interface contracts!
    for (const cls of program.classes) {
      for (const ifaceName of cls.interfaces) {
        const iface = interfaceMap.get(ifaceName);
        if (!iface) {
          throw new Error(`Compile error: Class '${cls.name}' implements unknown interface '${ifaceName}'`);
        }
        for (const reqMethod of iface.methods) {
          const found = findMethodInHierarchy(cls.name, reqMethod.name, reqMethod.params.length, classMap);
          if (!found) {
            throw new Error(
              `Compile error: Class '${cls.name}' must implement interface method '${ifaceName}.${reqMethod.name}(${reqMethod.params.map((p) => p.type).join(', ')})'`
            );
          }
        }
      }
    }

    const staticFields = new Map<string, Record<string, unknown>>();
    for (const cls of program.classes) {
      const statics: Record<string, unknown> = {};
      for (const f of cls.fields) {
        if (f.isStatic) {
          statics[f.name] = f.init ? evalExpr(f.init, [new Map()], null, cls.name) : defaultForType(f.type);
        }
      }
      staticFields.set(cls.name, statics);
    }

    // Built-in Farm API object
    const farmApi = {
      harvest: () => {
        const res = applyDroneAction(simState, { type: 'harvest' }, 'java');
        simState = res.state;
        actions.push({ type: 'harvest' });
        return res.ok;
      },
      till: () => {
        const res = applyDroneAction(simState, { type: 'till' }, 'java');
        simState = res.state;
        actions.push({ type: 'till' });
        return res.ok;
      },
      plant: (crop: string) => {
        const res = applyDroneAction(simState, { type: 'plant', crop: crop as CropId }, 'java');
        simState = res.state;
        actions.push({ type: 'plant', crop: crop as CropId });
        return res.ok;
      },
      move: (direction: string) => {
        const res = applyDroneAction(simState, { type: 'move', direction: direction as Direction }, 'java');
        simState = res.state;
        actions.push({ type: 'move', direction: direction as Direction });
        return res.ok;
      },
      useItem: (item: string) => {
        if (item === 'Water') {
          const res = applyDroneAction(simState, { type: 'use_water' }, 'java');
          simState = res.state;
          actions.push({ type: 'use_water' });
          return res.ok;
        }
        return false;
      },
      canHarvest: () => {
        const tile = getTileAt(simState, simState.drone.x, simState.drone.y);
        return Boolean(tile && tile.growth >= 100);
      },
      getPosX: () => simState.drone.x,
      getPosY: () => simState.drone.y,
      getWorldSize: () => simState.gridSize,
      getGroundType: () => getTileAt(simState, simState.drone.x, simState.drone.y)?.ground ?? 'Grassland',
      getEntityType: () => getTileAt(simState, simState.drone.x, simState.drone.y)?.crop ?? 'Grass',
      numItems: (item: string) => simState.resources[item as ResourceId] ?? 0,
      measure: () => getTileAt(simState, simState.drone.x, simState.drone.y)?.petals ?? 0,
      getYield: (crop: string) => getCropCurrentYield(crop as CropId, simState.unlockedUpgrades),
    };

    const globals: Env = new Map<string, unknown>([
      ['Farm', farmApi],
      [
        'Entity',
        {
          Grass: 'Grass',
          Bush: 'Bush',
          Tree: 'Tree',
          Carrot: 'Carrot',
          Pumpkin: 'Pumpkin',
          Sunflower: 'Sunflower',
          Cactus: 'Cactus',
          Dinosaur: 'Dinosaur',
        },
      ],
      [
        'Entities',
        {
          Grass: 'Grass',
          Bush: 'Bush',
          Tree: 'Tree',
          Carrot: 'Carrot',
          Pumpkin: 'Pumpkin',
          Sunflower: 'Sunflower',
          Cactus: 'Cactus',
          Dinosaur: 'Dinosaur',
        },
      ],
      ['Ground', { Grassland: 'Grassland', Soil: 'Soil' }],
      ['Grounds', { Grassland: 'Grassland', Soil: 'Soil' }],
      ['Direction', { North: 'North', South: 'South', East: 'East', West: 'West' }],
      [
        'Item',
        {
          Hay: 'Hay',
          Wood: 'Wood',
          Carrot: 'Carrot',
          Pumpkin: 'Pumpkin',
          Power: 'Power',
          Cactus: 'Cactus',
          Gold: 'Gold',
          Water: 'Water',
        },
      ],
      [
        'System',
        {
          out: {
            println: (...args: unknown[]) => logs.push(args.map(formatVal).join(' ')),
            print: (...args: unknown[]) => logs.push(args.map(formatVal).join(' ')),
          },
        },
      ],
      ['Math', { abs: Math.abs, max: Math.max, min: Math.min, sqrt: Math.sqrt, floor: Math.floor, ceil: Math.ceil, round: Math.round, pow: Math.pow }],
    ]);

    // Live SQLite3 Bridge for Java: FarmDB static helper + JDBC (DriverManager / Connection / Statement / PreparedStatement / ResultSet)
    function createJavaResultSet(res: SqlQueryResult): JavaObject {
      let cursor = -1;
      const colIndex = (colOrIdx: unknown): number => {
        if (typeof colOrIdx === 'number') {
          return Math.max(0, Math.floor(colOrIdx) - 1); // JDBC 1-based column index
        }
        const name = String(colOrIdx).toLowerCase();
        const idx = res.columns.findIndex((c) => c.toLowerCase() === name);
        if (idx < 0) {
          throw new Error(`SQLException: Column '${String(colOrIdx)}' not found in ResultSet [${res.columns.join(', ')}]`);
        }
        return idx;
      };
      const readCell = (colOrIdx: unknown): string | number | null => {
        if (cursor < 0 || cursor >= res.rows.length) {
          throw new Error('SQLException: ResultSet cursor out of bounds (call rs.next() first)');
        }
        return res.rows[cursor][colIndex(colOrIdx)] ?? null;
      };
      objectsCreated++;
      return {
        __javaObject: true,
        className: 'ResultSet',
        fields: {
          next: () => {
            cursor++;
            return cursor < res.rows.length;
          },
          getString: (c: unknown) => {
            const v = readCell(c);
            return v === null ? '' : String(v);
          },
          getInt: (c: unknown) => Math.trunc(Number(readCell(c) ?? 0)),
          getDouble: (c: unknown) => Number(readCell(c) ?? 0),
          getObject: (c: unknown) => readCell(c),
          rowCount: () => res.rows.length,
          columnCount: () => res.columns.length,
          close: () => null,
        },
      };
    }

    function runSqlFromJava(sql: string): SqlQueryResult {
      if (!db) {
        throw new Error('SQLException: Live SQLite database is not initialized');
      }
      const res = db.executeSingle(sql);
      sqlResults.push(res);
      if (res.error) {
        throw new Error(`SQLException: ${res.error}`);
      }
      return res;
    }

    function bindPreparedParams(templateSql: string, params: Map<number, unknown>): string {
      let paramIdx = 0;
      return templateSql.replace(/\?/g, () => {
        paramIdx++;
        const v = params.get(paramIdx);
        if (v === null || v === undefined) return 'NULL';
        if (typeof v === 'number' || typeof v === 'boolean') return String(Number(v));
        return `'${String(v).replace(/'/g, "''")}'`;
      });
    }

    const farmDbApi = {
      query: (sql: unknown) => createJavaResultSet(runSqlFromJava(String(sql ?? ''))),
      scalar: (sql: unknown) => {
        const res = runSqlFromJava(String(sql ?? ''));
        return res.rows[0]?.[0] ?? null;
      },
      execute: (sql: unknown) => runSqlFromJava(String(sql ?? '')).changes,
      tables: () => (db ? db.getSchemaMetadata().map((t) => t.name) : []),
    };

    const driverManagerApi = {
      getConnection: (_url?: unknown) => {
        objectsCreated++;
        return {
          __javaObject: true,
          className: 'Connection',
          fields: {
            createStatement: () => {
              objectsCreated++;
              return {
                __javaObject: true,
                className: 'Statement',
                fields: {
                  executeQuery: (sql: unknown) => createJavaResultSet(runSqlFromJava(String(sql ?? ''))),
                  executeUpdate: (sql: unknown) => runSqlFromJava(String(sql ?? '')).changes,
                  close: () => null,
                },
              };
            },
            prepareStatement: (templateSql: unknown) => {
              const bound = new Map<number, unknown>();
              const sqlText = String(templateSql ?? '');
              objectsCreated++;
              return {
                __javaObject: true,
                className: 'PreparedStatement',
                fields: {
                  setString: (idx: unknown, val: unknown) => {
                    bound.set(Number(idx), String(val ?? ''));
                    return null;
                  },
                  setInt: (idx: unknown, val: unknown) => {
                    bound.set(Number(idx), Math.trunc(Number(val ?? 0)));
                    return null;
                  },
                  setDouble: (idx: unknown, val: unknown) => {
                    bound.set(Number(idx), Number(val ?? 0));
                    return null;
                  },
                  executeQuery: () => createJavaResultSet(runSqlFromJava(bindPreparedParams(sqlText, bound))),
                  executeUpdate: () => runSqlFromJava(bindPreparedParams(sqlText, bound)).changes,
                  close: () => null,
                },
              };
            },
            close: () => null,
          },
        };
      },
    };

    globals.set('FarmDB', farmDbApi);
    globals.set('DriverManager', driverManagerApi);

    function tickStep() {
      steps++;
      if (steps > MAX_STEPS) {
        throw new Error('Execution limit exceeded (possible infinite loop)');
      }
    }

    function lookupVar(name: string, scopes: Env[], thisObj: JavaObject | null, currentClass: string | null): unknown {
      for (let i = scopes.length - 1; i >= 0; i--) {
        if (scopes[i].has(name)) return scopes[i].get(name);
      }
      if (thisObj && name in thisObj.fields) {
        return thisObj.fields[name];
      }
      if (currentClass && staticFields.get(currentClass) && name in staticFields.get(currentClass)!) {
        return staticFields.get(currentClass)![name];
      }
      if (classMap.has(name)) {
        return { __javaClassRef: true, className: name };
      }
      if (globals.has(name)) return globals.get(name);
      throw new Error(`Undefined symbol '${name}'`);
    }

    function setVar(name: string, val: unknown, scopes: Env[], thisObj: JavaObject | null, currentClass: string | null): void {
      for (let i = scopes.length - 1; i >= 0; i--) {
        if (scopes[i].has(name)) {
          scopes[i].set(name, val);
          return;
        }
      }
      if (thisObj && name in thisObj.fields) {
        thisObj.fields[name] = val;
        return;
      }
      if (currentClass && staticFields.get(currentClass) && name in staticFields.get(currentClass)!) {
        staticFields.get(currentClass)![name] = val;
        return;
      }
      scopes[scopes.length - 1].set(name, val);
    }

    function instantiateClass(className: string, args: unknown[]): JavaObject {
      if (className === 'ArrayList') {
        const list: unknown[] = [];
        const obj: JavaObject = {
          __javaObject: true,
          className: 'ArrayList',
          fields: {
            __items: list,
            add: (v: unknown) => {
              list.push(v);
              return true;
            },
            get: (i: number) => list[i],
            set: (i: number, v: unknown) => {
              list[i] = v;
              return v;
            },
            size: () => list.length,
            isEmpty: () => list.length === 0,
          },
        };
        objectsCreated++;
        return obj;
      }

      const cls = classMap.get(className);
      if (!cls) throw new Error(`Unknown class '${className}'`);

      const instance: JavaObject = { __javaObject: true, className, fields: {} };
      objectsCreated++;

      // Initialize fields along inheritance chain (base first)
      const chain = getClassChain(className, classMap);
      for (const c of chain) {
        for (const f of c.fields) {
          if (!f.isStatic) {
            instance.fields[f.name] = f.init
              ? evalExpr(f.init, [new Map()], instance, c.name)
              : defaultForType(f.type);
          }
        }
      }

      runConstructor(cls, instance, args);
      return instance;
    }

    function runConstructor(cls: ClassDecl, instance: JavaObject, args: unknown[]): void {
      const ctor = cls.constructors.find((c) => c.params.length === args.length);
      if (!ctor) {
        if (cls.constructors.length === 0 && args.length === 0) {
          if (cls.superClass) {
            const superCls = classMap.get(cls.superClass);
            if (superCls) runConstructor(superCls, instance, []);
          }
          return;
        }
        throw new Error(`No constructor for '${cls.name}' matching ${args.length} argument(s)`);
      }

      const scope: Env = new Map();
      ctor.params.forEach((p, idx) => scope.set(p.name, args[idx]));

      // If first stmt isn't super(), implicitly invoke no-arg super constructor if superclass exists
      const hasExplicitSuper = ctor.body.length > 0 && ctor.body[0].kind === 'superCall';
      if (!hasExplicitSuper && cls.superClass) {
        const superCls = classMap.get(cls.superClass);
        if (superCls && (superCls.constructors.length === 0 || superCls.constructors.some((c) => c.params.length === 0))) {
          runConstructor(superCls, instance, []);
        }
      }

      for (const stmt of ctor.body) {
        if (stmt.kind === 'superCall') {
          if (!cls.superClass) throw new Error(`Class '${cls.name}' has no superclass for super()`);
          const superCls = classMap.get(cls.superClass);
          if (!superCls) throw new Error(`Unknown superclass '${cls.superClass}'`);
          const evalArgs = stmt.args.map((a) => evalExpr(a, [scope], instance, cls.name));
          runConstructor(superCls, instance, evalArgs);
        } else {
          execStmt(stmt, [scope], instance, cls.name);
        }
      }
    }

    function invokeMethod(
      ownerClassName: string,
      methodName: string,
      args: unknown[],
      thisObj: JavaObject | null
    ): unknown {
      const found = findMethodInHierarchy(ownerClassName, methodName, args.length, classMap);
      if (!found) {
        throw new Error(`Method '${ownerClassName}.${methodName}' with ${args.length} arg(s) not found`);
      }
      const scope: Env = new Map();
      found.method.params.forEach((p, idx) => scope.set(p.name, args[idx]));
      try {
        for (const s of found.method.body) {
          execStmt(s, [scope], thisObj, found.owner);
        }
      } catch (sig) {
        if (sig instanceof ReturnSignal) return sig.value;
        throw sig;
      }
      return undefined;
    }

    function isInstanceOf(val: unknown, typeName: string): boolean {
      if (!val || typeof val !== 'object' || !('__javaObject' in val)) return false;
      let curr: string | null = (val as JavaObject).className;
      while (curr) {
        if (curr === typeName) return true;
        const c = classMap.get(curr);
        if (!c) break;
        if (c.interfaces.includes(typeName)) return true;
        curr = c.superClass;
      }
      return false;
    }

    function execStmt(stmt: Stmt, scopes: Env[], thisObj: JavaObject | null, currentClass: string | null): void {
      tickStep();
      switch (stmt.kind) {
        case 'block': {
          const childScope: Env = new Map();
          const nextScopes = [...scopes, childScope];
          for (const s of stmt.stmts) execStmt(s, nextScopes, thisObj, currentClass);
          return;
        }
        case 'var': {
          const val = stmt.init ? evalExpr(stmt.init, scopes, thisObj, currentClass) : defaultForType(stmt.varType);
          scopes[scopes.length - 1].set(stmt.name, val);
          return;
        }
        case 'expr': {
          evalExpr(stmt.expr, scopes, thisObj, currentClass);
          return;
        }
        case 'if': {
          const cond = evalExpr(stmt.cond, scopes, thisObj, currentClass);
          if (cond) execStmt(stmt.thenBranch, scopes, thisObj, currentClass);
          else if (stmt.elseBranch) execStmt(stmt.elseBranch, scopes, thisObj, currentClass);
          return;
        }
        case 'while': {
          while (evalExpr(stmt.cond, scopes, thisObj, currentClass)) {
            tickStep();
            try {
              execStmt(stmt.body, scopes, thisObj, currentClass);
            } catch (sig) {
              if (sig instanceof BreakSignal) break;
              if (sig instanceof ContinueSignal) continue;
              throw sig;
            }
          }
          return;
        }
        case 'for': {
          const loopScope: Env = new Map();
          const loopScopes = [...scopes, loopScope];
          if (stmt.init) execStmt(stmt.init, loopScopes, thisObj, currentClass);
          while (!stmt.cond || evalExpr(stmt.cond, loopScopes, thisObj, currentClass)) {
            tickStep();
            try {
              execStmt(stmt.body, loopScopes, thisObj, currentClass);
            } catch (sig) {
              if (sig instanceof BreakSignal) break;
              if (sig instanceof ContinueSignal) {
                if (stmt.update) evalExpr(stmt.update, loopScopes, thisObj, currentClass);
                continue;
              }
              throw sig;
            }
            if (stmt.update) evalExpr(stmt.update, loopScopes, thisObj, currentClass);
          }
          return;
        }
        case 'return': {
          const val = stmt.value ? evalExpr(stmt.value, scopes, thisObj, currentClass) : undefined;
          throw new ReturnSignal(val);
        }
        case 'break':
          throw new BreakSignal();
        case 'continue':
          throw new ContinueSignal();
        case 'superCall':
          return;
      }
    }

    function evalExpr(expr: Expr, scopes: Env[], thisObj: JavaObject | null, currentClass: string | null): unknown {
      tickStep();
      switch (expr.kind) {
        case 'literal':
          return expr.value;
        case 'this':
          return thisObj;
        case 'ident':
          return lookupVar(expr.name, scopes, thisObj, currentClass);
        case 'arrayLit':
          return expr.elements.map((e) => evalExpr(e, scopes, thisObj, currentClass));
        case 'newArray': {
          if (expr.elements) return expr.elements.map((e) => evalExpr(e, scopes, thisObj, currentClass));
          const len = expr.size ? Number(evalExpr(expr.size, scopes, thisObj, currentClass)) : 0;
          return Array.from({ length: len }, () => defaultForType(expr.elemType));
        }
        case 'new': {
          const args = expr.args.map((a) => evalExpr(a, scopes, thisObj, currentClass));
          return instantiateClass(expr.className, args);
        }
        case 'cast': {
          const val = evalExpr(expr.expr, scopes, thisObj, currentClass);
          if (expr.targetType === 'int') return Math.trunc(Number(val));
          if (expr.targetType === 'double' || expr.targetType === 'float') return Number(val);
          if (expr.targetType === 'String') return String(val);
          if (val && typeof val === 'object' && '__javaObject' in val) {
            if (!isInstanceOf(val, expr.targetType)) {
              throw new Error(`ClassCastException: cannot cast '${(val as JavaObject).className}' to '${expr.targetType}'`);
            }
          }
          return val;
        }
        case 'instanceof': {
          const val = evalExpr(expr.expr, scopes, thisObj, currentClass);
          return isInstanceOf(val, expr.typeName);
        }
        case 'member': {
          const rawObj: unknown = evalExpr(expr.object, scopes, thisObj, currentClass);
          if (rawObj === null || rawObj === undefined) throw new Error(`NullPointerException accessing '.${expr.prop}'`);
          if (Array.isArray(rawObj) && expr.prop === 'length') return rawObj.length;
          if (typeof rawObj === 'string' && expr.prop === 'length') return () => rawObj.length;
          const obj = rawObj as Record<string, unknown>;
          if (typeof obj === 'object' && '__javaObject' in obj) {
            const jObj = obj as unknown as JavaObject;
            if (expr.prop in jObj.fields) return jObj.fields[expr.prop];
            return { __boundMethod: true, target: jObj, methodName: expr.prop };
          }
          if (typeof obj === 'object' && '__javaClassRef' in obj) {
            const cName = String(obj.className);
            const statics = staticFields.get(cName);
            if (statics && expr.prop in statics) return statics[expr.prop];
            return { __staticMethod: true, className: cName, methodName: expr.prop };
          }
          return obj[expr.prop];
        }
        case 'index': {
          const arr = evalExpr(expr.object, scopes, thisObj, currentClass) as unknown[];
          const idx = Number(evalExpr(expr.index, scopes, thisObj, currentClass));
          return arr[idx];
        }
        case 'call': {
          const args = expr.args.map((a) => evalExpr(a, scopes, thisObj, currentClass));
          // Unqualified method call inside class
          if (expr.callee.kind === 'ident') {
            if (thisObj && findMethodInHierarchy(thisObj.className, expr.callee.name, args.length, classMap)) {
              return invokeMethod(thisObj.className, expr.callee.name, args, thisObj);
            }
            if (currentClass && findMethodInHierarchy(currentClass, expr.callee.name, args.length, classMap)) {
              return invokeMethod(currentClass, expr.callee.name, args, null);
            }
          }
          const fn = evalExpr(expr.callee, scopes, thisObj, currentClass) as Record<string, unknown> | ((...a: unknown[]) => unknown);
          if (typeof fn === 'function') {
            return fn(...args);
          }
          if (fn && typeof fn === 'object' && '__boundMethod' in fn) {
            const target = fn.target as JavaObject;
            const mName = String(fn.methodName);
            // Polymorphic dispatch on runtime className!
            return invokeMethod(target.className, mName, args, target);
          }
          if (fn && typeof fn === 'object' && '__staticMethod' in fn) {
            return invokeMethod(String(fn.className), String(fn.methodName), args, null);
          }
          throw new Error('Attempted to call a non-callable expression');
        }
        case 'unary': {
          const v = evalExpr(expr.expr, scopes, thisObj, currentClass);
          if (expr.op === '!') return !v;
          if (expr.op === '-') return -Number(v);
          return v;
        }
        case 'postfix': {
          const current = Number(evalExpr(expr.target, scopes, thisObj, currentClass));
          const updated = expr.op === '++' ? current + 1 : current - 1;
          assignTarget(expr.target, updated, scopes, thisObj, currentClass);
          return current;
        }
        case 'assign': {
          const rhs = evalExpr(expr.value, scopes, thisObj, currentClass);
          if (expr.op === '=') {
            assignTarget(expr.target, rhs, scopes, thisObj, currentClass);
            return rhs;
          }
          const lhs = evalExpr(expr.target, scopes, thisObj, currentClass);
          let nextVal: unknown = rhs;
          if (expr.op === '+=') nextVal = typeof lhs === 'string' || typeof rhs === 'string' ? String(lhs) + String(rhs) : Number(lhs) + Number(rhs);
          if (expr.op === '-=') nextVal = Number(lhs) - Number(rhs);
          if (expr.op === '*=') nextVal = Number(lhs) * Number(rhs);
          if (expr.op === '/=') nextVal = Number(lhs) / Number(rhs);
          assignTarget(expr.target, nextVal, scopes, thisObj, currentClass);
          return nextVal;
        }
        case 'binary': {
          if (expr.op === '&&') return Boolean(evalExpr(expr.left, scopes, thisObj, currentClass)) && Boolean(evalExpr(expr.right, scopes, thisObj, currentClass));
          if (expr.op === '||') return Boolean(evalExpr(expr.left, scopes, thisObj, currentClass)) || Boolean(evalExpr(expr.right, scopes, thisObj, currentClass));
          const l = evalExpr(expr.left, scopes, thisObj, currentClass);
          const r = evalExpr(expr.right, scopes, thisObj, currentClass);
          switch (expr.op) {
            case '+':
              return typeof l === 'string' || typeof r === 'string' ? formatVal(l) + formatVal(r) : Number(l) + Number(r);
            case '-':
              return Number(l) - Number(r);
            case '*':
              return Number(l) * Number(r);
            case '/':
              return Number(l) / Number(r);
            case '%':
              return Number(l) % Number(r);
            case '==':
              return l === r;
            case '!=':
              return l !== r;
            case '<':
              return Number(l) < Number(r);
            case '>':
              return Number(l) > Number(r);
            case '<=':
              return Number(l) <= Number(r);
            case '>=':
              return Number(l) >= Number(r);
          }
          return null;
        }
      }
    }

    function assignTarget(
      target: Expr,
      value: unknown,
      scopes: Env[],
      thisObj: JavaObject | null,
      currentClass: string | null
    ): void {
      if (target.kind === 'ident') {
        setVar(target.name, value, scopes, thisObj, currentClass);
        return;
      }
      if (target.kind === 'member') {
        const obj = evalExpr(target.object, scopes, thisObj, currentClass);
        if (obj && typeof obj === 'object' && '__javaObject' in obj) {
          (obj as JavaObject).fields[target.prop] = value;
          return;
        }
        if (obj && typeof obj === 'object' && '__javaClassRef' in obj) {
          const cName = String((obj as Record<string, unknown>).className);
          if (!staticFields.has(cName)) staticFields.set(cName, {});
          staticFields.get(cName)![target.prop] = value;
          return;
        }
        (obj as Record<string, unknown>)[target.prop] = value;
        return;
      }
      if (target.kind === 'index') {
        const arr = evalExpr(target.object, scopes, thisObj, currentClass) as unknown[];
        const idx = Number(evalExpr(target.index, scopes, thisObj, currentClass));
        arr[idx] = value;
        return;
      }
      throw new Error('Invalid assignment target');
    }

    // Entry point: Main.main(String[] args), or any class with static main, or top-level statements
    const mainClass =
      program.classes.find((c) => c.name === 'Main' && c.methods.some((m) => m.name === 'main')) ??
      program.classes.find((c) => c.methods.some((m) => m.name === 'main' && m.isStatic));

    if (mainClass) {
      const mainMethod = mainClass.methods.find((m) => m.name === 'main')!;
      invokeMethod(mainClass.name, 'main', mainMethod.params.length === 1 ? [[]] : [], null);
    } else if (program.topStmts.length > 0) {
      const rootScope: Env = new Map();
      for (const s of program.topStmts) execStmt(s, [rootScope], null, null);
    } else {
      logs.push('Compiled cleanly (add a public static void main(String[] args) method to execute).');
    }

    return {
      language: 'java',
      logs,
      actions,
      sqlResults: sqlResults.length > 0 ? sqlResults : undefined,
      javaStats: {
        classes: program.classes.map((c) => c.name),
        interfaces: program.interfaces.map((i) => i.name),
        objectsCreated,
      },
    };
  } catch (err) {
    return {
      language: 'java',
      logs,
      actions,
      sqlResults: sqlResults.length > 0 ? sqlResults : undefined,
      error: err instanceof Error ? err.message : String(err),
    };
  }
}

function getClassChain(className: string, classMap: Map<string, ClassDecl>): ClassDecl[] {
  const chain: ClassDecl[] = [];
  let curr: string | null = className;
  const seen = new Set<string>();
  while (curr && !seen.has(curr)) {
    seen.add(curr);
    const cls = classMap.get(curr);
    if (!cls) break;
    chain.unshift(cls);
    curr = cls.superClass;
  }
  return chain;
}

function findMethodInHierarchy(
  className: string,
  methodName: string,
  arity: number,
  classMap: Map<string, ClassDecl>
): { owner: string; method: MethodDecl } | null {
  let curr: string | null = className;
  const seen = new Set<string>();
  while (curr && !seen.has(curr)) {
    seen.add(curr);
    const cls = classMap.get(curr);
    if (!cls) break;
    const found = cls.methods.find((m) => m.name === methodName && m.params.length === arity);
    if (found) return { owner: cls.name, method: found };
    curr = cls.superClass;
  }
  return null;
}

function defaultForType(type: string): unknown {
  if (type === 'int' || type === 'double' || type === 'float' || type === 'long') return 0;
  if (type === 'boolean') return false;
  if (type === 'String') return '';
  return null;
}

function formatVal(v: unknown): string {
  if (v === null || v === undefined) return 'null';
  if (typeof v === 'object' && '__javaObject' in v) {
    const obj = v as JavaObject;
    return `${obj.className}@${JSON.stringify(obj.fields)}`;
  }
  return String(v);
}
