/**
 * What Pi's own argument check leaves to a guess: an enum value in another spelling
 * ("bludgeoning" for "Bludgeoning") is the value it means, and one that is not on the
 * list is answered with the list.
 */

import { isRecord } from "./util.js";

const key = (value: string): string => value.toLowerCase().replace(/[\s_-]+/g, "");

/** A copy of the arguments with every enum string in its declared spelling. */
export function prepareArguments(schema: unknown, args: unknown): unknown {
	const wrong: string[] = [];
	const prepared = walk(schema, args, "", wrong);
	if (wrong.length > 0) {
		throw new Error(`参数不对，什么都没执行。改好后重新调用：\n${wrong.join("\n")}`);
	}
	return prepared;
}

function walk(schema: unknown, value: unknown, path: string, wrong: string[]): unknown {
	if (!isRecord(schema)) {
		return value;
	}
	if (Array.isArray(schema.enum) && typeof value === "string" && !schema.enum.includes(value)) {
		const near = schema.enum.filter((option): option is string => typeof option === "string" && key(option) === key(value));
		if (near.length === 1) {
			return near[0];
		}
		wrong.push(`- ${path} 不能是 ${JSON.stringify(value)}，只能是：${schema.enum.join("、")}`);
		return value;
	}
	if (Array.isArray(value)) {
		return value.map((item, index) => walk(schema.items, item, `${path}[${index}]`, wrong));
	}
	if (isRecord(value) && isRecord(schema.properties)) {
		const properties = schema.properties;
		return Object.fromEntries(Object.entries(value).map(([name, item]) => [
			name,
			Object.hasOwn(properties, name) ? walk(properties[name], item, path ? `${path}.${name}` : name, wrong) : item,
		]));
	}
	return value;
}
